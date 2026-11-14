using System.Runtime.InteropServices;
using System.Text;
using LiveMaker.Core.Archive;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class WindowShellTests
{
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
