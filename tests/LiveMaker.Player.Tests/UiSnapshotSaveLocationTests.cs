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
        Assert.True(GetClientRect(handle, out var client));
        int dpi = (int)GetDpiForWindow(handle); Assert.InRange(client.Bottom, 282 * dpi / 96 - 2, 282 * dpi / 96 + 2);
        nint active = GetDlgItem(handle, Win32DebugWindows.SaveLocationDialog.ActiveId);
        nint cli = GetDlgItem(handle, Win32DebugWindows.SaveLocationDialog.CliId);
        Assert.Equal(0x8280, (long)(GetWindowLongPtrW(active, -16) & 0xffff));
        Assert.Contains("lmplayer_data", WindowText(active), StringComparison.Ordinal);
        Assert.False(IsWindowVisible(cli), "The empty command-line note must not cover the active path row.");
        UiSnapshotFontDialogTests.Capture(handle, directory, "save-location-zh");

        port.Locale.Chinese = false;
        Until(() => WindowText(handle) == "Save Location");
        nint defaultCombo = GetDlgItem(handle, Win32DebugWindows.SaveLocationDialog.DefaultId);
        nint gameCombo = GetDlgItem(handle, Win32DebugWindows.SaveLocationDialog.GameId);
        nint browse = GetDlgItem(handle, Win32DebugWindows.SaveLocationDialog.BrowseId);
        Assert.True((long)SendMessageW(defaultCombo, 0x147, 0, 0) >= 0);
        Assert.True((long)SendMessageW(gameCombo, 0x147, 0, 0) >= 0);
         Assert.True((long)SendMessageW(defaultCombo, 0x154, -1, 0) >= 24 * dpi / 96);
         Assert.True((long)SendMessageW(gameCombo, 0x154, -1, 0) >= 24 * dpi / 96);
         Assert.True(IsWindowEnabled(browse));
         Assert.Equal("OK", WindowText(GetDlgItem(handle, 1))); Assert.Equal("Cancel", WindowText(GetDlgItem(handle, 2)));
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
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32")] private static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, System.Text.StringBuilder text, int count);
}
