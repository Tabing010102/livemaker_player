using FontStashSharp;

namespace LiveMaker.Media.Text;

/// <summary>Render-thread owned font systems. Glyphs are rasterized at output pixel size.</summary>
public sealed class FontProvider(SystemFontCatalog catalog, IEnumerable<string>? fallbackNames = null) : IDisposable, ITextMetrics
{
    private static readonly string[] Defaults = ["Microsoft YaHei", "MS Gothic", "Noto Sans CJK SC", "Segoe UI", "Arial", "DejaVu Sans"];
    private string[] fallbacks = (fallbackNames ?? []).Concat(Defaults).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private readonly Dictionary<(string, bool, bool), FontSystem> systems = [];
    private readonly Dictionary<SystemFontFace, byte[]> data = [];

    public void SetFallbacks(IEnumerable<string> names)
    {
        var next = names.Concat(Defaults).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (fallbacks.SequenceEqual(next, StringComparer.OrdinalIgnoreCase)) return;
        foreach (var system in systems.Values) system.Dispose();
        systems.Clear(); fallbacks = next;
    }

    public SpriteFontBase GetFont(TextStyle style, float outputScale)
    {
        if (!(outputScale > 0) || !float.IsFinite(outputScale)) throw new ArgumentOutOfRangeException(nameof(outputScale));
        if (!(style.Size > 0) || !float.IsFinite(style.Size)) throw new ArgumentOutOfRangeException(nameof(style));
        var key = (style.FontFamily, style.Bold, style.Italic);
        if (!systems.TryGetValue(key, out var system))
        {
            var faces = new[] { style.FontFamily }.Concat(fallbacks).Select(n => catalog.Find(n, style.Bold, style.Italic)).OfType<SystemFontFace>().Distinct().ToArray();
            if (faces.Length == 0) throw new InvalidOperationException($"No fonts found for {style.FontFamily} or the fallback chain.");
            system = new FontSystem(new FontSystemSettings { GlyphRenderResult = GlyphRenderResult.NonPremultiplied }) { UseKernings = false };
            try
            {
                foreach (var face in faces)
                {
                    if (!data.TryGetValue(face, out var bytes)) data.Add(face, bytes = face.Load());
                    system.AddFont(bytes);
                }
                systems.Add(key, system);
            }
            catch { system.Dispose(); throw; }
        }
        return system.GetFont(style.Size * outputScale);
    }

    public TextMeasure Measure(string text, TextStyle style, float outputScale)
    {
        var font = GetFont(style, outputScale);
        // Per-element advances deliberately disable kerning: reveal/caret positions stay stable.
        float advance = font.MeasureString(text).X / outputScale;
        return new(advance + style.LetterSpacing, font.LineHeight / outputScale);
    }

    public void Dispose()
    {
        foreach (var system in systems.Values) system.Dispose();
        systems.Clear(); data.Clear();
    }
}
