using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;
using static LiveMaker.Player.Tests.UiSnapshotConsoleTests;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class UiSnapshotCacheSettingsTests
{
    [Fact]
    public void CaptureModelessDraftValidationAndLiveReadingsWithoutActivation()
    {
        string? directory = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(directory)) Capture(Directory.CreateDirectory(directory).FullName);
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for cache editor snapshots.");
    }

    [SupportedOSPlatform("windows")]
    private static void Capture(string dir)
    {
        string root = PerformanceSettingsTests.Scratch(); var s = PerformanceSettingsTests.Load(root); long? bytes = null;
        Dictionary<string, CacheStatistics> Stats()
        {
            var stats = PerformanceSettingsTests.Example(s.Budgets);
            if (bytes.HasValue) stats["images"] = stats["images"] with { Bytes = bytes.Value };
            return stats;
        }
        var port = new DebugCommandQueue { Locale = new(true) }; var log = new PlayerLog();
        using var recorder = new PerformanceRecording(root, () => "sample", () => default, Stats, TimeProvider.System);
        var perf = new PerformanceCommands(s, recorder, Stats, _ => { }, () => 1, false, () => { });
        using var windows = new Win32DebugWindows(port, log); using var vm = new LmVm(new MemoryScriptSource());
        using var session = new DebugSession(vm, port, log) { Player = new PerformanceSettingsTests.Host(root, perf), OpenCache = snapshot => windows.OpenCache(snapshot, activate: false) };
        void Run(string cmd) { var t = port.Submit(cmd); session.RunPending(); Assert.True(t.GetAwaiter().GetResult().Success); }
        void Until(Func<bool> done)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 5000) { session.RunPending(); if (done()) return; Thread.Sleep(10); }
            Assert.Fail("The offscreen cache editor did not refresh.");
        }
        Run("cache edit"); nint h = windows.CacheHandle; Assert.NotEqual(0, h);
        nint Control(int id) => GetDlgItem(h, id);
        void CaptureState(string name)
        {
            Assert.NotEqual(h, GetForegroundWindow()); Assert.True(GetWindowRect(h, out var r) && r.Right < 0);
            UiSnapshotFontDialogTests.Capture(h, dir, "cache-dialog-" + name);
        }
        var image = Control(Win32DebugWindows.CacheDialog.FirstEdit); var idle = Control(Win32DebugWindows.CacheDialog.FirstEdit + 4);
        var never = Control(Win32DebugWindows.CacheDialog.NeverId); var preset = Control(Win32DebugWindows.CacheDialog.PresetId);
        var current = Control(Win32DebugWindows.CacheDialog.FirstCurrent); var error = Control(Win32DebugWindows.CacheDialog.ErrorId);
        Until(() => IsWindowVisible(h) && Text(current) == "11.9 MiB");
        Assert.Equal("5.9 MiB", Text(Control(Win32DebugWindows.CacheDialog.FirstPinned))); Assert.Equal("—", Text(Control(Win32DebugWindows.CacheDialog.FirstPinned + 3)));
        Assert.Equal("128 MiB（默认）", Text(preset)); CaptureState("zh");
        Run("lang en"); Until(() => Text(h) == "Cache Settings"); Assert.Equal("128 MiB (default)", Text(preset)); CaptureState("en");
        Run("lang zh"); Until(() => Text(h) == "缓存设置");
        SendMessageW(preset, 0x14e, 4, 0); SendMessageW(h, 0x111, (1 << 16) | Win32DebugWindows.CacheDialog.PresetId, preset);
        Assert.Equal("512", Text(image)); Assert.Equal("64", Text(Control(Win32DebugWindows.CacheDialog.FirstEdit + 3)));
        SendMessageW(h, 0x111, Win32DebugWindows.CacheDialog.RestoreId, 0);
        // Actual common-control buddy increments, even for a non-multiple of 16.
        SetWindowTextW(image, "190"); PostMessageW(image, 0x100, 0x26, 1); PostMessageW(image, 0x101, 0x26, 1); Until(() => Text(image) == "206");
        PostMessageW(idle, 0x100, 0x26, 1); PostMessageW(idle, 0x101, 0x26, 1); Until(() => Text(idle) == "35");
        SetWindowTextW(idle, "30"); SetWindowTextW(image, "192");
        SendMessageW(never, 0xf1, 1, 0); SendMessageW(h, 0x111, Win32DebugWindows.CacheDialog.NeverId, never);
        Assert.Equal("自定义", Text(preset)); Assert.False(IsWindowEnabled(idle)); CaptureState("custom-zh");
        bytes = CacheBudgets.MiB; Run("cache edit"); Assert.Equal(h, windows.CacheHandle);
        Until(() => Text(current) == "1.0 MiB"); Assert.Equal("192", Text(image)); Assert.False(IsWindowEnabled(idle)); // Refresh/raise preserves draft.
        bytes = null; SendMessageW(h, 0x111, Win32DebugWindows.CacheDialog.RestoreId, 0); Until(() => Text(current) == "11.9 MiB");
        SetWindowTextW(image, "5000"); SendMessageW(h, 0x111, 1, 0);
        Assert.Equal("图片上限须在 0–4096 MiB 之间。", Text(error)); Assert.False(File.Exists(s.GlobalPath)); CaptureState("error-zh");
        SendMessageW(h, 0x111, Win32DebugWindows.CacheDialog.RestoreId, 0);
        Assert.True(IsWindowEnabled(idle)); Assert.Equal("128", Text(image)); Assert.Equal("", Text(error));
        SetWindowTextW(image, "192"); SetWindowTextW(idle, "45"); PostMessageW(image, 0x100, 13, 0);
        Until(() => !IsWindowVisible(h)); Assert.Equal(192 * CacheBudgets.MiB, s.Budgets.Image); Assert.Equal(45, s.IdleSeconds.Value);
        Assert.True(File.Exists(s.GlobalPath)); long cursor = 0; LogView? view = null;
        var echoes = log.Read(ref cursor, ref view, out _).Select(line => line.Message).Where(m => m.StartsWith("> cache ", StringComparison.Ordinal));
        Assert.Equal(["> cache edit", "> cache edit", "> cache image 192", "> cache idle 45"], echoes);
        windows.OpenCache(new(CacheBudgets.Default, 30), activate: false); Until(() => IsWindowVisible(h));
        Assert.Equal("—", Text(current)); Assert.Equal("—", Text(Control(Win32DebugWindows.CacheDialog.FirstPinned)));
        SetWindowTextW(image, "8"); PostMessageW(image, 0x100, 27, 0); Until(() => !IsWindowVisible(h)); Assert.Equal(192 * CacheBudgets.MiB, s.Image.Value);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect r);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string value);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
}
