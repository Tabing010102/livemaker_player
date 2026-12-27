using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;
using static LiveMaker.Player.Tests.UiSnapshotFontDialogTests;

namespace LiveMaker.Player.Tests;

[SupportedOSPlatform("windows")]
public sealed class UiSnapshotSpeedDialogTests
{
    [Fact]
    public async Task CaptureOffscreenSpeedDialogAndPreserveDraftAcrossLanguageSwitch()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows native speed dialog.");
        string? directory = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (string.IsNullOrWhiteSpace(directory)) Assert.Skip("Set LM_UI_SNAPSHOT_DIR to capture real offscreen UI.");
        directory = Directory.CreateDirectory(directory).FullName;

        var port = new DebugCommandQueue { Locale = new(true) }; var log = new PlayerLog();
        using var windows = new Win32DebugWindows(port, log); using var vm = new LmVm(new MemoryScriptSource());
        using var session = new DebugSession(vm, port, log);
        windows.OpenSpeedDialog(new(8, false), activate: false);
        nint hwnd = windows.SpeedHandle; Assert.NotEqual(0, hwnd);
        Until(() => IsWindowVisible(hwnd));
        nint input = GetDlgItem(hwnd, Win32DebugWindows.SpeedDialog.InputId);
        nint maximum = GetDlgItem(hwnd, Win32DebugWindows.SpeedDialog.MaxId);
        Assert.True(GetWindowRect(hwnd, out var rect) && rect.Right < 0); Assert.NotEqual(hwnd, GetForegroundWindow());
        Assert.Equal("8", Text(input)); Capture(hwnd, directory, "speed-dialog-zh");

        SetWindowTextW(input, "12.5"); SendMessageW(maximum, 0xf1, 1, 0); PostMessageW(hwnd, 0x111, Win32DebugWindows.SpeedDialog.MaxId, maximum);
        Until(() => SendMessageW(maximum, 0xf0, 0, 0) != 0 && !IsWindowEnabled(input));
        var language = port.Submit("lang en"); session.RunPending(); Assert.True((await language).Success);
        Until(() => Text(hwnd) == "Custom Speed");
        Assert.Equal("12.5", Text(input)); Assert.Equal(1, SendMessageW(maximum, 0xf0, 0, 0));
        Capture(hwnd, directory, "speed-dialog-en");
    }

    private static void Until(Func<bool> predicate)
    {
        Assert.True(SpinWait.SpinUntil(predicate, TimeSpan.FromSeconds(5)), "Speed dialog did not reach the requested state.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string value);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, System.Text.StringBuilder value, int length);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint message, nint w, nint l);
    private static string Text(nint hwnd) { var value = new System.Text.StringBuilder(256); GetWindowTextW(hwnd, value, value.Capacity); return value.ToString(); }
}
