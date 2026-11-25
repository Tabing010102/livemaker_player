using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace LiveMaker.Media.Text;

/// <summary>Positive LOGFONT height selects a character cell. Its em and baseline belong to the
/// authored font even when a different face supplies the outlines.</summary>
internal readonly record struct ScriptFontCell(float Em, float Baseline)
{
    internal static ScriptFontCell Resolve(FontStorage storage, SystemFontFace? face, int height, bool bold, bool italic)
    {
        if (face is null) return new(height, MathF.Round(height * (220f / 256))); // MS Gothic proportions
        if (OperatingSystem.IsWindows() && WithFont<ScriptFontCell?>(face, height, bold, italic, dc => GetTextMetricsW(dc, out var tm) && tm.Height > tm.InternalLeading
            ? new(tm.Height - tm.InternalLeading, tm.Ascent) : null) is { } cell) return cell;
        // A private/package face or a non-Windows host has no GDI realization.
        using var lease = storage.Open(face);
        return lease.Face.DesignCell(height);
    }

    [SupportedOSPlatform("windows")]
    internal static unsafe int[]? Widths(SystemFontFace face, int height, bool bold, bool italic, int first) => WithFont(face, height, bold, italic, dc =>
    {
        const int count = 64;
        Abc* abc = stackalloc Abc[count];
        if (!GetCharABCWidthsW(dc, (uint)first, (uint)(first + count - 1), abc)) return null;
        var widths = new int[count]; for (int i = 0; i < count; i++) widths[i] = abc[i].A + abc[i].B + Math.Max(0, abc[i].C);
        return widths;
    });

    [SupportedOSPlatform("windows")]
    private static unsafe T? WithFont<T>(SystemFontFace face, int height, bool bold, bool italic, Func<nint, T?> read)
    {
        string family = face.Face.FamilyNames.FirstOrDefault(n => n is { NameId: 1, Language: 0x409 })?.Value ?? face.Face.Names[0];
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) return default;
        nint font = CreateFontW(height, 0, 0, 0, bold ? 700 : 400, italic ? 1u : 0, 0, 0, 1, 0, 0, 4, 0, family);
        nint old = font == 0 ? 0 : SelectObject(dc, font);
        try
        {
            char* name = stackalloc char[32];
            if (old == 0 || GetTextFaceW(dc, 32, name) <= 0 || !face.Face.Names.Contains(new string(name), StringComparer.OrdinalIgnoreCase)) return default;
            return read(dc);
        }
        finally { if (old != 0) SelectObject(dc, old); if (font != 0) DeleteObject(font); DeleteDC(dc); }
    }

    [StructLayout(LayoutKind.Sequential, Size = 60)] private struct TextMetric { public int Height, Ascent, Descent, InternalLeading; }
    [StructLayout(LayoutKind.Sequential)] private struct Abc { public int A, B, C; }
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int height, int width, int escapement, int orientation,
        int weight, uint italic, uint underline, uint strike, uint charset, uint output, uint clip, uint quality, uint pitch, string family);
    [DllImport("gdi32")] private static extern unsafe int GetTextFaceW(nint dc, int count, char* name);
    [DllImport("gdi32")] private static extern bool GetTextMetricsW(nint dc, out TextMetric metrics);
    [DllImport("gdi32")] private static extern unsafe bool GetCharABCWidthsW(nint dc, uint first, uint last, Abc* abc);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
}
