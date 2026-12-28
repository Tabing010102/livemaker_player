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
    private static readonly string[] Defaults = OperatingSystem.IsMacOS()
        ? ["Hiragino Sans GB", "Hiragino Sans", "Arial"] : ["Microsoft YaHei", "MS Gothic", "Noto Sans CJK SC", "Segoe UI", "Arial", "DejaVu Sans"];
    private string[] fallbacks = (fallbackNames ?? []).Concat(Defaults).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    // Keep references to the actual rasterizer sources (owned/disposed by FontSystem).
    // FontStash chooses the first drawable glyph's ascent, including for fallback glyphs.
    private sealed class GlyphSources(FontStorage storage, SystemFontFace[] faces, StbTrueTypeSharpSettings settings) : IFontLoader
    {
        private static readonly int[] CjkReferenceGlyphs = ['字', '永', '中', '日', '漢', '汉'];
        private static readonly int[] LatinReferenceGlyphs = ['H', 'M', 'b', 'd', 'g', 'p'];
        private readonly List<IFontSource> sources = [];
        private readonly Dictionary<(int, float), (int Ascent, int Advance, int Top, int Bottom)?> metrics = [];
        private readonly Dictionary<float, (int Top, int Bottom)?> referenceMetrics = [];
        public IFontSource Load(byte[] data)
        {
            var source = new StbFontSource(storage, faces[sources.Count], settings);
            sources.Add(source); return source;
        }
        public SystemFontFace PrimaryFace => faces[0];
        public (int Ascent, int Advance, int Top, int Bottom)? Metric(FontSystem system, int code, float em)
        {
            if (metrics.TryGetValue((code, em), out var found)) return found;
            if (((ITextShapingInfoProvider)system).GetFontSourceId(code) is int index && sources[index].GetGlyphId(code) is int glyph)
            {
                found = Metric(sources[index], glyph, em);
            }
            return metrics[(code, em)] = found;
        }
        public (int Top, int Bottom)? ReferenceEnvelope(float em)
        {
            if (referenceMetrics.TryGetValue(em, out var found)) return found;
            found = ReferenceEnvelope(CjkReferenceGlyphs, em) ?? ReferenceEnvelope(LatinReferenceGlyphs, em);
            return referenceMetrics[em] = found;
        }
        private (int Top, int Bottom)? ReferenceEnvelope(IEnumerable<int> codepoints, float em)
        {
            int top = 0, bottom = 0; bool found = false;
            foreach (int code in codepoints)
                if (sources[0].GetGlyphId(code) is int glyph)
                {
                    var metric = Metric(sources[0], glyph, em);
                    top = Math.Min(top, metric.Top); bottom = Math.Max(bottom, metric.Bottom); found = true;
                }
            return found ? (top, bottom) : null;
        }
        private static (int Ascent, int Advance, int Top, int Bottom) Metric(IFontSource source, int glyph, float em)
        {
            source.GetMetricsForSize(em, out int ascent, out _, out _);
            source.GetGlyphMetrics(glyph, em, out int advance, out _, out int top, out int right, out int bottom);
            return (ascent, Math.Max(advance, right), top, bottom); // ABC: A+B+max(C,0), including right overhang
        }
    }
    private sealed record SystemEntry(FontSystem System, GlyphSources? Glyphs) { public long LastUse { get; set; } }
    private readonly Dictionary<(string, bool, bool, bool), SystemEntry> systems = [];
    private readonly Dictionary<(string, bool, bool, int), ScriptFontCell> cells = [];
    private readonly Dictionary<(string, bool, bool, int, int), int[]?> abcWidths = [];
    private readonly Dictionary<(string, bool, bool), SystemFontFace?> scriptFaces = [];
    private readonly FontStorage storage = new();
    private bool disposed;
    private readonly Dictionary<(string, int, bool, bool), LftFont> pixelFonts = [];
    internal long MetricsRevision { get; private set; }
    public void AddPixelFont(LftFont font)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        pixelFonts[(font.Name.ToUpperInvariant(), font.Height, font.Bold, font.Italic)] = font;
        MetricsRevision++;
    }
    public void LoadPixelFonts(LiveMaker.Core.Archive.GameFileSystem files, System.Text.Encoding encoding, Action<string>? diagnostic = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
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
    public FontStorageStatistics StorageStatistics => storage.Statistics(catalog.ManagedBytes + pixelFonts.Values.Sum(f => f.ResidentBytes));
    public CacheStatistics Statistics
    {
        get
        {
            var s = StorageStatistics;
            return new(systems.Count + pixelFonts.Count, s.ManagedBytes, hits, misses, evictions) { FontStorage = s };
        }
    }
    public IEnumerable<object> AtlasTextures => systems.Values.SelectMany(e => e.System.Atlases).Select(a => a.Texture).OfType<object>();
    /// <summary>Changes when a font system discards atlas handles. Render adapters can skip their page census on ordinary frames.</summary>
    public long AtlasRevision { get; private set; }
    public Action<MediaOperation>? Operation { get; set; }
    public void BeginFrame() => generation++;
    public void TrimUnused()
    {
        if (systems.Count > 16)
            foreach (var (key, entry) in systems.OrderBy(p => p.Value.LastUse).ToArray())
            {
                if (systems.Count <= 16 || entry.LastUse == generation) break;
                entry.System.Dispose(); systems.Remove(key); evictions++; AtlasRevision++;
            }
    }
    /// <summary>Layouts store styles/metrics, never atlas handles; rebuilding glyphs preserves positions.</summary>
    public void ResetAtlases() { foreach (var entry in systems.Values) entry.System.Reset(); AtlasRevision++; }

    public void SetFallbacks(IEnumerable<string> names) => SetFallbacks(names, reloadFiles: false);

    public void SetFallbacks(IEnumerable<string> names, bool reloadFiles)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var next = names.Concat(Defaults).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (!reloadFiles && fallbacks.SequenceEqual(next, StringComparer.OrdinalIgnoreCase)) return;
        ClearSystems(); fallbacks = next;
        if (reloadFiles) catalog.RefreshFiles();
    }

    private void ClearSystems()
    {
        foreach (var entry in systems.Values) entry.System.Dispose();
        systems.Clear(); cells.Clear(); abcWidths.Clear(); scriptFaces.Clear(); MetricsRevision++; AtlasRevision++;
    }

    private SystemEntry GetSystem(TextStyle style)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        bool game = style.ScriptFont is not null || style.FixedPitch.HasValue;
        var key = (style.FontFamily, style.Bold, style.Italic, game);
        if (!systems.TryGetValue(key, out var entry))
        {
            misses++;
            long started = Stopwatch.GetTimestamp();
            var faces = new[] { style.FontFamily }.Concat(fallbacks).Select(n => catalog.Find(n, style.Bold, style.Italic)).OfType<SystemFontFace>().Distinct().ToArray();
            if (faces.Length == 0) throw new InvalidOperationException($"No fonts found for {style.FontFamily} or the fallback chain.");
            var settings = new FontSystemSettings { GlyphRenderResult = GlyphRenderResult.NonPremultiplied, TextShaper = null };
            var sources = new GlyphSources(storage, faces, game ? new() { UseEmToPixelsScale = true } : new()
            { UseEmToPixelsScale = settings.UseEmToPixelsScale, UseOldRasterizer = settings.StbTrueTypeUseOldRasterizer, KernelWidth = settings.KernelWidth, KernelHeight = settings.KernelHeight });
            settings.FontLoader = sources;
            var system = new FontSystem(settings) { UseKernings = false };
            try
            {
                // FontStashSharp 1.6.2 calls our loader synchronously, once per AddFont. An empty
                // argument is sufficient ONLY with TextShaper=null (no RegisterTtfFont(byte[])).
                for (int i = 0; i < faces.Length; i++) system.AddFont(Array.Empty<byte>());
                Operation?.Invoke(new("font-load", style.FontFamily, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
                systems.Add(key, entry = new(system, game ? sources : null));
            }
            catch { system.Dispose(); throw; }
        }
        else hits++;
        entry.LastUse = generation;
        return entry;
    }

    private ScriptFontCell Cell(TextStyle style)
    {
        int raw = Math.Max(1, (int)MathF.Round(style.Size / style.UserScale));
        var key = (style.ScriptFont ?? style.FontFamily, style.Bold, style.Italic, raw);
        if (!cells.TryGetValue(key, out var cell)) cells[key] = cell = ScriptFontCell.Resolve(storage, catalog.Find(key.Item1, style.Bold, style.Italic), raw, style.Bold, style.Italic);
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
        int width = 0; int? ascent = null;
        foreach (var rune in text.EnumerateRunes())
            if (entry.Glyphs!.Metric(entry.System, rune.Value, font.FontSize) is { } glyph)
            {
                ascent ??= glyph.Ascent; width += glyph.Advance;
            }
        // The authored face keeps its GDI baseline. A replacement face gets one baseline for the
        // entire style/output-scale pair, based on its own representative glyph envelope.
        int baseline = (int)MathF.Round(cell.Baseline * outputScale), room = (int)MathF.Round(style.Size * outputScale);
        int targetBaseline = baseline;
        if (style.ScriptFont is not null && !SameFace(entry.Glyphs.PrimaryFace, ScriptFace(style)) && entry.Glyphs.ReferenceEnvelope(font.FontSize) is { } reference)
        {
            int lo = Math.Min(-reference.Top, room - reference.Bottom);
            int hi = Math.Max(-reference.Top, room - reference.Bottom);
            targetBaseline = Math.Clamp(baseline, lo, hi);
        }
        offset.Y = targetBaseline - (ascent ?? 0);
        if (style.FixedPitch.HasValue) offset += new Vector2(style.OutlineWidth * outputScale);
        if (style.FixedPitch == true) offset.X += Math.Max(0, MathF.Floor((style.Size * outputScale - width) / 2));
        return font;
    }

    internal (int Ascent, int Top, int Bottom, int SourceIndex)? DrawingGlyphMetric(TextStyle style, float outputScale, Rune rune)
    {
        var entry = GetSystem(style);
        if (entry.Glyphs is null) return null;
        var font = entry.System.GetFont(Cell(style).Em * outputScale);
        int sourceIndex = ((ITextShapingInfoProvider)entry.System).GetFontSourceId(rune.Value) is int index ? index : -1;
        return entry.Glyphs.Metric(entry.System, rune.Value, font.FontSize) is { } metric
            ? (metric.Ascent, metric.Top, metric.Bottom, sourceIndex) : null;
    }

    private static bool SameFace(SystemFontFace actual, SystemFontFace? expected) => expected is not null &&
        (actual.Asset.Buffer is null && expected.Asset.Buffer is null || ReferenceEquals(actual.Asset.Buffer, expected.Asset.Buffer)) &&
        string.Equals(actual.Path, expected.Path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) &&
        actual.Face.Index == expected.Face.Index && actual.Face.Offset == expected.Face.Offset;

    private SystemFontFace? ScriptFace(TextStyle style)
    {
        var key = (style.ScriptFont!, style.Bold, style.Italic);
        if (!scriptFaces.TryGetValue(key, out var face)) scriptFaces[key] = face = catalog.Find(key.Item1, key.Item2, key.Item3);
        return face;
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
        if (disposed) return;
        ClearSystems(); pixelFonts.Clear(); disposed = true;
    }
}
