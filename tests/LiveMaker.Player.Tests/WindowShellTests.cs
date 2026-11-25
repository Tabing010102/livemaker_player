using System.Runtime.InteropServices;
using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Player.Shell;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class WindowShellTests
{
    [Fact]
    public void KeySnapshotsKeepPolledEdgeOrderAndSurviveTheNextRead()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 on Windows.");
        using var window = new PlayerWindow(64, 64, 100, 100, hidden: true);
        // Only this hidden HWND receives the messages; the edge order follows the key table, then intercepted F12.
        Raylib.PollInputEvents();
        PostInput(window.Handle, 0x100, 'Z', 0x002c0001);
        PostInput(window.Handle, 0x100, 'A', 0x001e0001);
        PostInput(window.Handle, 0x100, 0x7b, 0x00580001);
        PostInput(window.Handle, 0x102, '\ud840', 1);
        var first = window.ReadInput();
        Raylib.PollInputEvents();
        PostInput(window.Handle, 0x101, 'Z', unchecked((int)0xc02c0001));
        PostInput(window.Handle, 0x101, 'A', unchecked((int)0xc01e0001));
        PostInput(window.Handle, 0x102, '\udc00', 1);
        var second = window.ReadInput();
        Assert.Equal([(int)KeyboardKey.A, (int)KeyboardKey.Z, (int)KeyboardKey.F12], first.PressedKeys);
        Assert.Equal([(int)KeyboardKey.A, (int)KeyboardKey.Z], first.DownKeys); Assert.Empty(first.ReleasedKeys); Assert.Empty(first.Text);
        Assert.Equal(first.DownKeys, second.ReleasedKeys); Assert.Empty(second.PressedKeys); Assert.Empty(second.DownKeys); Assert.Equal("𠀀", second.Text);
    }
    // These tests own the hidden HWND on this thread and sample it before the next raylib frame.
    // Dispatch only the message we posted; do not translate keys into extra character commits.
    internal static void PostInput(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        Assert.True(PathNative.PostMessageW(hwnd, message, wParam, lParam));
        Assert.True(PathNative.GetMessageW(out var posted, hwnd, message, message) > 0); PathNative.DispatchMessageW(ref posted);
    }

    [Fact]
    public void HiddenWindowKeepsUnicodeTitleLoadsArchiveCursorAndRestoresFullscreenSize()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 on Windows.");
        var game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(game)) Assert.Skip("Set LM_SAMPLE_GAME.");
        using var window = new PlayerWindow(800, 600, 800, 600, true, "窓口・中文");
        var title = new StringBuilder(256); GetWindowTextW(window.Handle, title, title.Capacity);
        Assert.Equal(window.Title, title.ToString());
        Assert.True(window.Dpi.X > 0);
        window.SetScale(.5); int width = Raylib.GetScreenWidth(), height = Raylib.GetScreenHeight();
        window.SetFullscreen(true); Assert.True(window.Fullscreen);
        window.SetFullscreen(false); Assert.False(window.Fullscreen);
        Assert.Equal((width, height), (Raylib.GetScreenWidth(), Raylib.GetScreenHeight()));
        using var files = GameFileSystem.Open(game);
        var errors = new List<string>();
        window.SetCursorSource("ノベルシステム/画像/hand.cur", p => files.ReadAllBytes(p), errors.Add);
        Assert.Empty(errors); Assert.Equal(1, window.LoadedCursors); Assert.EndsWith("hand.cur", window.CursorSource, StringComparison.Ordinal);
        window.SetCursorSource("missing.cur", p => files.ReadAllBytes(p), errors.Add); Assert.Equal("", window.CursorSource);
        window.SetCursorSource("ノベルシステム/画像/hand.cur", p => files.ReadAllBytes(p), errors.Add);
        window.SetCursorSource("missing.cur", p => files.ReadAllBytes(p), errors.Add); Assert.Equal("", window.CursorSource); Assert.Single(errors);
        window.SetCursorSource("", p => files.ReadAllBytes(p), errors.Add); Assert.Equal("", window.CursorSource);
        Assert.Throws<InvalidDataException>(() => { if (OperatingSystem.IsWindows()) Win32Cursor.CursorResource([0, 0, 1, 0]); });
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, StringBuilder text, int count);
}
