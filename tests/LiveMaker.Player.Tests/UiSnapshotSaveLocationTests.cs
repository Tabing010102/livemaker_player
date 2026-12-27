using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

[Collection("Player paths"), SupportedOSPlatform("windows")]
public sealed class UiSnapshotSaveLocationTests
{
    [Fact]
    public void CaptureChineseAndEnglishSaveLocationWindowWithoutActivation()
    {
        string? directory = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(directory)) Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for save-location snapshots.");
        directory = Directory.CreateDirectory(directory).FullName;
        var port = new DebugCommandQueue { Locale = new(true) };
        var log = new PlayerLog();
        using var windows = new Win32DebugWindows(port, log);
        var snapshot = new SaveLocationUiSnapshot(SaveLocationMode.GameData, SaveLocationMode.Custom,
            Path.Combine(directory, "custom saves"), Path.Combine(directory, "game"), Path.Combine(directory, "game", "lmplayer_data", "save"), false);
        windows.OpenSaveLocation(snapshot, activate: false);
        nint handle = windows.SaveLocationHandle;
        Until(() => IsWindowVisible(handle));
        Assert.True(GetWindowRect(handle, out var rect) && rect.Right < 0);
        Assert.NotEqual(handle, GetForegroundWindow());
        UiSnapshotFontDialogTests.Capture(handle, directory, "save-location-zh");

        port.Locale.Chinese = false;
        Until(() => WindowText(handle) == "Save Location");
        UiSnapshotFontDialogTests.Capture(handle, directory, "save-location-en");

        static string WindowText(nint hwnd)
        {
            int length = GetWindowTextLengthW(hwnd); var buffer = new System.Text.StringBuilder(length + 1);
            GetWindowTextW(hwnd, buffer, buffer.Capacity); return buffer.ToString();
        }
        static void Until(Func<bool> predicate) => Assert.True(SpinWait.SpinUntil(predicate, TimeSpan.FromSeconds(5)), "Save location window did not reach the requested state.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, System.Text.StringBuilder text, int count);
}
