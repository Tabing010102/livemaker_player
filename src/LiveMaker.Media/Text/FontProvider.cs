using FontStashSharp;
using LiveMaker.Media.Diagnostics;
using System.Diagnostics;

namespace LiveMaker.Media.Text;

/// <summary>Render-thread owned font systems. Glyphs are rasterized at output pixel size.</summary>
public sealed class FontProvider(SystemFontCatalog catalog, IEnumerable<string>? fallbackNames = null) : IDisposable, ITextMetrics
{
    private static readonly string[] Defaults = ["Microsoft YaHei", "MS Gothic", "Noto Sans CJK SC", "Segoe UI", "Arial", "DejaVu Sans"];
    private string[] fallbacks = (fallbackNames ?? []).Concat(Defaults).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private sealed record SystemEntry(FontSystem System, SystemFontFace[] Faces) { public long LastUse { get; set; } }
    private readonly Dictionary<(string, bool, bool), SystemEntry> systems = [];
    private readonly Dictionary<SystemFontFace, byte[]> data = [];
    private readonly Dictionary<(string, int, bool, bool), LftFont> pixelFonts = [];
    public void AddPixelFont(LftFont font) => pixelFonts[(font.Name.ToUpperInvariant(), font.Height, font.Bold, font.Italic)] = font;
    public void LoadPixelFonts(LiveMaker.Core.Archive.GameFileSystem files, System.Text.Encoding encoding, Action<string>? diagnostic = null)
    {
        pixelFonts.Clear();
        IEnumerable<string> names = files.Archive?.ActiveEntries.Select(e => e.Name) ?? [];
        foreach (string root in new[] { files.GameDirectory, files.TranslationFilesDirectory }.OfType<string>())
            if (Directory.Exists(root)) names = names.Concat(Directory.EnumerateFiles(root, "*.lft", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(root, p))
                .Where(p => !p.StartsWith("translations" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
        foreach (string name in names.Where(n => n.EndsWith(".lft", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
        {
            try { AddPixelFont(new(files.ReadAllBytes(name), encoding)); }
            catch (Exception ex) when (ex is IOException or ArgumentException or OverflowException or NotSupportedException) { diagnostic?.Invoke($"LFT {name}: {ex.Message}"); }
        }
    }
    public LftFont? PixelFont(TextStyle style) => pixelFonts.GetValueOrDefault((style.FontFamily.ToUpperInvariant(), (int)MathF.Round(style.Size), style.Bold, style.Italic));
    public bool TryPixelGlyphs(string text, TextStyle style, out LftFont font, out IReadOnlyList<LftGlyph> glyphs)
    {
        font = PixelFont(style)!; glyphs = [];
        if (font is null) return false;
        var list = new List<LftGlyph>();
        foreach (var rune in text.EnumerateRunes()) { if (!font.TryGlyph(rune, out var glyph)) return false; list.Add(glyph); }
        glyphs = list; return true;
    }
    private long generation, hits, misses, evictions;
    public CacheStatistics Statistics => new(systems.Count + pixelFonts.Count, data.Values.Sum(v => v.LongLength) + pixelFonts.Values.Sum(f => f.ResidentBytes), hits, misses, evictions);
    public IEnumerable<object> AtlasTextures => systems.Values.SelectMany(e => e.System.Atlases).Select(a => a.Texture).OfType<object>();
    public Action<MediaOperation>? Operation { get; set; }
    public void BeginFrame() => generation++;
    public void TrimUnused()
    {
        foreach (var (key, entry) in systems.OrderBy(p => p.Value.LastUse).ToArray())
        {
            if (systems.Count <= 16 || entry.LastUse == generation) break;
            entry.System.Dispose(); systems.Remove(key); evictions++;
        }
        var used = systems.Values.SelectMany(e => e.Faces).ToHashSet();
        foreach (var face in data.Keys.Where(f => !used.Contains(f)).ToArray()) data.Remove(face);
    }
    /// <summary>Layouts store styles/metrics, never atlas handles; rebuilding glyphs preserves positions.</summary>
    public void ResetAtlases() { foreach (var entry in systems.Values) entry.System.Reset(); }

    public void SetFallbacks(IEnumerable<string> names)
    {
        var next = names.Concat(Defaults).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (fallbacks.SequenceEqual(next, StringComparer.OrdinalIgnoreCase)) return;
        foreach (var entry in systems.Values) entry.System.Dispose();
        systems.Clear(); data.Clear(); fallbacks = next;
    }

    public SpriteFontBase GetFont(TextStyle style, float outputScale)
    {
        if (!(outputScale > 0) || !float.IsFinite(outputScale)) throw new ArgumentOutOfRangeException(nameof(outputScale));
        if (!(style.Size > 0) || !float.IsFinite(style.Size)) throw new ArgumentOutOfRangeException(nameof(style));
        var key = (style.FontFamily, style.Bold, style.Italic);
        if (!systems.TryGetValue(key, out var entry))
        {
            misses++;
            long started = Stopwatch.GetTimestamp();
            var faces = new[] { style.FontFamily }.Concat(fallbacks).Select(n => catalog.Find(n, style.Bold, style.Italic)).OfType<SystemFontFace>().Distinct().ToArray();
            if (faces.Length == 0) throw new InvalidOperationException($"No fonts found for {style.FontFamily} or the fallback chain.");
            var system = new FontSystem(new FontSystemSettings { GlyphRenderResult = GlyphRenderResult.NonPremultiplied }) { UseKernings = false };
            try
            {
                foreach (var face in faces)
                {
                    if (!data.TryGetValue(face, out var bytes)) data.Add(face, bytes = face.Load());
                    system.AddFont(bytes);
                }
                systems.Add(key, entry = new(system, faces));
                Operation?.Invoke(new("font-load", style.FontFamily, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
            }
            catch { system.Dispose(); throw; }
        }
        else hits++;
        entry.LastUse = generation;
        return entry.System.GetFont(style.Size * outputScale);
    }

    public TextMeasure Measure(string text, TextStyle style, float outputScale)
    {
        if (TryPixelGlyphs(text, style, out var pixel, out var glyphs)) return new(glyphs.Sum(g => g.Advance) + style.LetterSpacing, pixel.Height);
        var font = GetFont(style, outputScale);
        // Per-element advances deliberately disable kerning: reveal/caret positions stay stable.
        float advance = font.MeasureString(text).X / outputScale;
        return new(advance + style.LetterSpacing, font.LineHeight / outputScale);
    }

    public void Dispose()
    {
        foreach (var entry in systems.Values) entry.System.Dispose();
        systems.Clear(); data.Clear(); pixelFonts.Clear();
    }
}
