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
        Until(() => UiSnapshotConsoleTests.Text(output).Contains(ui.Format(UiText.PsCacheNote, ui[UiText.PsStandard]), StringComparison.Ordinal));
        Until(() => Menu(1).Contains("[x] 标准（推荐）", StringComparison.Ordinal)); // First detached status has also reached the status bar.
        UiSnapshotConsoleTests.SaveWindow(hwnd, Path.Combine(outDir, "perf-cache-zh.png"));
        Run("cache image 192"); Run("filelevel debug");
        string Menu(int top, int? sub = null) => UiSnapshotConsoleTests.MenuText(hwnd, top, sub);
        Until(() => Menu(1).Contains("[x] [disabled] 自定义（图片 192 / 纹理 256 / 音频 128 / 字形 32 MiB）", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(outDir, "perf-menu-game-zh.txt"), Menu(1));
        string perfMenu = Menu(1, 7); Assert.Contains("记录 30 秒性能数据\tperf record 30", perfMenu, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(outDir, "perf-menu-perf-zh.txt"), perfMenu);
        Until(() => Menu(3, 0).Contains("[x] [disabled] 自定义（文件 debug，raylib info）", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(outDir, "perf-menu-log-zh.txt"), Menu(3, 0));
        Run("cache standard"); Run("lang en");
        Until(() => Menu(1).Contains("[x] Standard (recommended)", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(outDir, "perf-menu-game-en.txt"), Menu(1));
    }
}
