using FontStashSharp;
using FontStashSharp.Interfaces;
using FontStashSharp.Rasterizers.StbTrueTypeSharp;
using LiveMaker.Media.Diagnostics;
using System.Diagnostics;
using System.Numerics;
using System.Text;

namespace LiveMaker.Media.Text;

/// <summary>Render-thread owned font systems. Glyphs are rasterized at output pixel size.</summary>
public sealed class FontProvider(SystemFontCatalog catalog, IEnumerable<string>? fallbackNames = null) : IDisposable, ITextMetrics
{
    private static readonly string[] Defaults = ["Microsoft YaHei", "MS Gothic", "Noto Sans CJK SC", "Segoe UI", "Arial", "DejaVu Sans"];
    private string[] fallbacks = (fallbackNames ?? []).Concat(Defaults).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    // Keep references to the actual rasterizer sources (owned/disposed by FontSystem).
    // FontStash chooses the first drawable glyph's ascent, including for fallback glyphs.
    private sealed class GlyphSources : IFontLoader
    {
        private readonly StbTrueTypeSharpLoader loader = new(new() { UseEmToPixelsScale = true });
        private readonly List<IFontSource> sources = [];
        private readonly Dictionary<(int, float), (int Ascent, int Advance, int Top, int Bottom)?> metrics = [];
        public IFontSource Load(byte[] data) { var source = loader.Load(data); sources.Add(source); return source; }
        public (int Ascent, int Advance, int Top, int Bottom)? Metric(FontSystem system, int code, float em)
        {
            if (metrics.TryGetValue((code, em), out var found)) return found;
            if (((ITextShapingInfoProvider)system).GetFontSourceId(code) is int index && sources[index].GetGlyphId(code) is int glyph)
            {
                var source = sources[index]; source.GetMetricsForSize(em, out int ascent, out _, out _);
                source.GetGlyphMetrics(glyph, em, out int advance, out _, out int top, out int right, out int bottom);
                found = (ascent, Math.Max(advance, right), top, bottom); // ABC: A+B+max(C,0), including right overhang
            }
            return metrics[(code, em)] = found;
        }
    }
    private sealed record SystemEntry(FontSystem System, SystemFontFace[] Faces, GlyphSources? Glyphs) { public long LastUse { get; set; } }
    private readonly Dictionary<(string, bool, bool, bool), SystemEntry> systems = [];
    private readonly Dictionary<(string, bool, bool, int), ScriptFontCell> cells = [];
    private readonly Dictionary<(string, bool, bool, int, int), int[]?> abcWidths = [];
    private readonly Dictionary<SystemFontFace, byte[]> data = [];
    private readonly Dictionary<(string, int, bool, bool), LftFont> pixelFonts = [];
    internal long MetricsRevision { get; private set; }
    public void AddPixelFont(LftFont font)
    {
        pixelFonts[(font.Name.ToUpperInvariant(), font.Height, font.Bold, font.Italic)] = font;
        MetricsRevision++;
    }
    public void LoadPixelFonts(LiveMaker.Core.Archive.GameFileSystem files, System.Text.Encoding encoding, Action<string>? diagnostic = null)
    {
        pixelFonts.Clear(); MetricsRevision++;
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
    public LftFont? PixelFont(TextStyle style) => pixelFonts.Count == 0 ? null : pixelFonts.GetValueOrDefault((style.FontFamily.ToUpperInvariant(), (int)MathF.Round(style.Size / style.UserScale), style.Bold, style.Italic));
    public float EmptyRowHeight(TextStyle style)
    {
        float effects = style.FixedPitch.HasValue ? 2 * style.OutlineWidth + style.ShadowOffset.Y : 0;
        return PixelFont(style) is { } pixel ? pixel.Height + effects / style.UserScale : style.Size + effects;
    }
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
    /// <summary>Changes when a font system discards atlas handles. Render adapters can skip their page census on ordinary frames.</summary>
    public long AtlasRevision { get; private set; }
    private bool sweepFaces;
    public Action<MediaOperation>? Operation { get; set; }
    public void BeginFrame() => generation++;
    public void TrimUnused()
    {
        if (systems.Count > 16)
            foreach (var (key, entry) in systems.OrderBy(p => p.Value.LastUse).ToArray())
            {
                if (systems.Count <= 16 || entry.LastUse == generation) break;
                entry.System.Dispose(); systems.Remove(key); evictions++; AtlasRevision++; sweepFaces = true;
            }
        if (!sweepFaces) return; // All successfully loaded face data still belongs to a resident system.
        var used = systems.Values.SelectMany(e => e.Faces).ToHashSet();
        foreach (var face in data.Keys.Where(f => !used.Contains(f)).ToArray()) data.Remove(face);
        sweepFaces = false;
    }
    /// <summary>Layouts store styles/metrics, never atlas handles; rebuilding glyphs preserves positions.</summary>
    public void ResetAtlases() { foreach (var entry in systems.Values) entry.System.Reset(); AtlasRevision++; }

    public void SetFallbacks(IEnumerable<string> names)
    {
        var next = names.Concat(Defaults).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (fallbacks.SequenceEqual(next, StringComparer.OrdinalIgnoreCase)) return;
        foreach (var entry in systems.Values) entry.System.Dispose();
        systems.Clear(); data.Clear(); fallbacks = next; MetricsRevision++; AtlasRevision++;
    }

    private SystemEntry GetSystem(TextStyle style)
    {
        bool game = style.ScriptFont is not null || style.FixedPitch.HasValue;
        var key = (style.FontFamily, style.Bold, style.Italic, game);
        if (!systems.TryGetValue(key, out var entry))
        {
            misses++;
            long started = Stopwatch.GetTimestamp();
            var faces = new[] { style.FontFamily }.Concat(fallbacks).Select(n => catalog.Find(n, style.Bold, style.Italic)).OfType<SystemFontFace>().Distinct().ToArray();
            if (faces.Length == 0) throw new InvalidOperationException($"No fonts found for {style.FontFamily} or the fallback chain.");
            var sources = game ? new GlyphSources() : null;
            var system = new FontSystem(new FontSystemSettings { GlyphRenderResult = GlyphRenderResult.NonPremultiplied, FontLoader = sources }) { UseKernings = false };
            try
            {
                foreach (var face in faces)
                {
                    if (!data.TryGetValue(face, out var bytes)) data.Add(face, bytes = face.Load());
                    system.AddFont(bytes);
                }
                systems.Add(key, entry = new(system, faces, sources));
                Operation?.Invoke(new("font-load", style.FontFamily, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
            }
            catch { system.Dispose(); sweepFaces = true; throw; }
        }
        else hits++;
        entry.LastUse = generation;
        return entry;
    }

    private ScriptFontCell Cell(TextStyle style)
    {
        int raw = Math.Max(1, (int)MathF.Round(style.Size / style.UserScale));
        var key = (style.ScriptFont ?? style.FontFamily, style.Bold, style.Italic, raw);
        if (!cells.TryGetValue(key, out var cell)) cells[key] = cell = ScriptFontCell.Resolve(catalog.Find(key.Item1, style.Bold, style.Italic), raw, style.Bold, style.Italic);
        return new(cell.Em * style.UserScale, cell.Baseline * style.UserScale);
    }

    private int? NativeAdvance(TextStyle style, SystemEntry entry, Rune rune)
    {
        if (!OperatingSystem.IsWindows() || !rune.IsBmp || style.ScriptFont is not null && style.ScriptFont != style.FontFamily ||
            ((ITextShapingInfoProvider)entry.System).GetFontSourceId(rune.Value) != 0) return null;
        int height = Math.Max(1, (int)MathF.Round(style.Size / style.UserScale)), block = rune.Value & ~63;
        var key = (style.FontFamily, style.Bold, style.Italic, height, block);
        if (!abcWidths.TryGetValue(key, out var widths)) abcWidths[key] = widths = catalog.Find(style.FontFamily, style.Bold, style.Italic) is { } face
            ? ScriptFontCell.Widths(face, height, style.Bold, style.Italic, block) : null;
        return widths?[rune.Value - block];
    }

    public SpriteFontBase GetFont(TextStyle style, float outputScale)
    {
        if (!(outputScale > 0) || !float.IsFinite(outputScale)) throw new ArgumentOutOfRangeException(nameof(outputScale));
        if (!(style.Size > 0) || !float.IsFinite(style.Size)) throw new ArgumentOutOfRangeException(nameof(style));
        var entry = GetSystem(style);
        return entry.System.GetFont((entry.Glyphs is null ? style.Size : Cell(style).Em) * outputScale);
    }

    /// <summary>Draw inside the outline inset, on the author's baseline, centering narrow ink in a fixed cell.</summary>
    public SpriteFontBase DrawingFont(string text, TextStyle style, float outputScale, out Vector2 offset)
    {
        offset = Vector2.Zero;
        var entry = GetSystem(style);
        if (entry.Glyphs is null) return entry.System.GetFont(style.Size * outputScale);
        var cell = Cell(style);
        var font = entry.System.GetFont(cell.Em * outputScale);
        int width = 0, top = 0, bottom = 0; int? ascent = null;
        foreach (var rune in text.EnumerateRunes())
            if (entry.Glyphs!.Metric(entry.System, rune.Value, font.FontSize) is { } glyph)
            {
                ascent ??= glyph.Ascent; width += glyph.Advance;
                top = Math.Min(top, glyph.Top); bottom = Math.Max(bottom, glyph.Bottom);
            }
        // Keep the reference baseline whenever ink fits. A substitute's longer descender or accent
        // may need the spare pixels at the opposite edge of the same cell (never clip per glyph).
        int baseline = (int)MathF.Round(cell.Baseline * outputScale), room = (int)MathF.Round(style.Size * outputScale);
        offset.Y = Math.Clamp(baseline, -top, Math.Max(-top, room - bottom)) - (ascent ?? 0);
        if (style.FixedPitch.HasValue) offset += new Vector2(style.OutlineWidth * outputScale);
        if (style.FixedPitch == true) offset.X += Math.Max(0, MathF.Floor((style.Size * outputScale - width) / 2));
        return font;
    }

    public TextMeasure Measure(string text, TextStyle style, float outputScale)
    {
        float border = style.FixedPitch.HasValue ? 2 * style.OutlineWidth : 0;
        Vector2 effects = style.FixedPitch.HasValue ? new Vector2(border) + style.ShadowOffset : Vector2.Zero;
        if (TryPixelGlyphs(text, style, out var pixel, out var glyphs)) return new(glyphs.Sum(g => g.Advance) + (style.LetterSpacing + effects.X) / style.UserScale, pixel.Height + effects.Y / style.UserScale);
        if (style.FixedPitch == true) return new(style.Size + (style.Italic ? MathF.Floor(style.Size / 5) : 0) + effects.X + style.LetterSpacing, style.Size + effects.Y);
        if (style.FixedPitch == false)
        {
            var entry = GetSystem(style); float em = Cell(style).Em * outputScale, width = 0;
            foreach (var rune in text.EnumerateRunes()) width += NativeAdvance(style, entry, rune) is int native ? native * style.UserScale :
                (entry.Glyphs!.Metric(entry.System, rune.Value, em)?.Advance ?? 0) / outputScale;
            return new(width + effects.X + style.LetterSpacing + (style.Italic ? MathF.Floor(style.Size / 5) : 0), style.Size + effects.Y);
        }
        var font = GetFont(style, outputScale);
        // Per-element advances deliberately disable kerning: reveal/caret positions stay stable.
        float advance = font.MeasureString(text).X / outputScale;
        return new(advance + style.LetterSpacing, style.ScriptFont is not null ? style.Size : font.LineHeight / outputScale);
    }

    public void Dispose()
    {
        foreach (var entry in systems.Values) entry.System.Dispose();
        systems.Clear(); data.Clear(); pixelFonts.Clear(); AtlasRevision++;
    }
}
