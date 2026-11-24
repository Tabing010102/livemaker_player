using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Raylib_cs;

namespace LiveMaker.Player.Shell;

internal sealed class GameScreenshots(string saveDirectory, Action<string> savePng, Action<string> saved)
{
    private static int serial;
    internal static string NextName() => string.Create(CultureInfo.InvariantCulture, $"shot-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Interlocked.Increment(ref serial)}.png");
    internal string Save(string? selected)
    {
        string path = Path.GetFullPath(selected ?? Path.Combine(saveDirectory, "screenshots", NextName()));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); savePng(path);
        saved(Path.GetFileName(path)); return path;
    }

    // raylib 6.0 EndDrawing polls the keyboard and exports screenshotNNN.png itself. On Windows
    // the window proc consumes F12 before GLFW. Other backends have no such hook: suppress only the
    // native file export inside EndDrawing (all Player file output uses its own renderer/VFS).
    internal static unsafe void EndDrawing()
    {
        if (OperatingSystem.IsWindows()) { Raylib.EndDrawing(); return; }
        Raylib.SetSaveFileDataCallback(&DiscardFrameExport);
        try { Raylib.EndDrawing(); } finally { Raylib.SetSaveFileDataCallback(null); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe CBool DiscardFrameExport(sbyte* path, void* data, int size) => true;
}
