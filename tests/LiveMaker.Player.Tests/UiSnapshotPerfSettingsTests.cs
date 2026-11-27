using System.Diagnostics;
using System.Runtime.Versioning;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class UiSnapshotPerfSettingsTests
{
    [Fact]
    public void CaptureCacheOutputAndNativeMenuStatesOffscreen()
    {
        string? outDir = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(outDir)) Capture(outDir);
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for offscreen performance snapshots.");
    }

    [SupportedOSPlatform("windows")]
    private static void Capture(string outDir)
    {
        Directory.CreateDirectory(outDir); string root = PerformanceSettingsTests.Scratch();
        var s = PerformanceSettingsTests.Load(root); var ui = new ConsoleLocale(true);
        var port = new DebugCommandQueue { Locale = ui }; var log = new PlayerLog(); using var ray = new RaylibLog(log);
        using var recorder = new PerformanceRecording(root, () => "test", () => default, () => PerformanceSettingsTests.Example(s.Budgets), TimeProvider.System);
        var perf = new PerformanceCommands(s, recorder, () => PerformanceSettingsTests.Example(s.Budgets), _ => { }, () => 1, false, () => { });
        using var vm = new LmVm(new MemoryScriptSource()); using var session = new DebugSession(vm, port, log) { Player = new PerformanceSettingsTests.Host(root, perf), RayLog = ray, Settings = s };
        using var windows = new Win32DebugWindows(port, log); var hwnd = windows.ConsoleHandle; windows.ShowConsoleOffscreen();
        void Run(string cmd) { var t = port.Submit(cmd); session.RunPending(); Assert.True(t.GetAwaiter().GetResult().Success); }
        void Until(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 5000) { session.RunPending(); if (done()) return; Thread.Sleep(15); }
            Assert.Fail("Offscreen console snapshot did not refresh.");
        }
        Run("cache"); var output = UiSnapshotConsoleTests.GetDlgItem(hwnd, 101);
        Until(() => UiSnapshotConsoleTests.Text(output).Contains(ui[UiText.PsCacheNote], StringComparison.Ordinal));
        Until(() => Menu(1).Contains("[x] 128 MiB（默认）", StringComparison.Ordinal)); // First detached status has also reached the status bar.
        UiSnapshotConsoleTests.SaveWindow(hwnd, Path.Combine(outDir, "perf-cache-zh.png"));
        string Menu(int top, int? sub = null) => UiSnapshotConsoleTests.MenuText(hwnd, top, sub);
        var gameItems = ConsoleMenu.Build(ui, session.Status(), true, false)[1].Items!;
        int cache = Array.FindIndex(gameItems, i => i.Id == nameof(UiText.PsCache)), perfPage = Array.FindIndex(gameItems, i => i.Id == nameof(UiText.CPerf));
        var zh = Menu(1, cache); Assert.Contains("[x] 30 秒（默认）", zh, StringComparison.Ordinal); File.WriteAllText(Path.Combine(outDir, "cache-menu-zh.txt"), zh);
        Run("cache idle off"); Run("help cache");
        Until(() => UiSnapshotConsoleTests.Text(output).Contains("示例: cache idle 60", StringComparison.Ordinal));
        UiSnapshotConsoleTests.ResizeOffscreen(hwnd, 1220, 600); // Include the full help usage and description with the fixed log prefix.
        UiSnapshotConsoleTests.SaveWindow(hwnd, Path.Combine(outDir, "cache-console-zh.png"));
        Run("cache 256"); Run("cache image 192"); Run("cache idle 45"); Run("filelevel debug");
        Until(() => Menu(1).Contains("[x] [disabled] 自定义（图片 192 / 纹理 256 / 音频 128 / 字形 32 MiB）", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(outDir, "perf-menu-game-zh.txt"), Menu(1));
        string perfMenu = Menu(1, perfPage); Assert.Contains("记录 30 秒性能数据\tperf record 30", perfMenu, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(outDir, "perf-menu-perf-zh.txt"), perfMenu);
        Until(() => Menu(3, 0).Contains("[x] [disabled] 自定义（文件 debug，raylib info）", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(outDir, "perf-menu-log-zh.txt"), Menu(3, 0));
        Run("lang en"); Until(() => Menu(1, cache) is var menu && menu.StartsWith("&Game", StringComparison.Ordinal) && menu.Contains("[x] [disabled] Custom (45 s)", StringComparison.Ordinal));
        var en = Menu(1, cache); Assert.Contains("[x] [disabled] Custom (image 192 / texture 256 / audio 128 / atlas 32 MiB)", en, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(outDir, "cache-menu-en.txt"), en);
        Run("cache default"); Until(() => Menu(1).Contains("[x] 128 MiB (default)", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(outDir, "perf-menu-game-en.txt"), Menu(1));
    }
}
