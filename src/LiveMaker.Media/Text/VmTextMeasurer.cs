using System.Numerics;
using System.Runtime.CompilerServices;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;

namespace LiveMaker.Media.Text;

/// <summary>One layout serves rendering and VM caret properties, without replaying expressions or notifications.</summary>
public sealed class VmTextMeasurer(FontProvider fonts, GameMediaCache media, string? fontOverride = null) : ITextMeasurer
{
    private sealed record Cached(long ObjectRevision, TextPlayback? Playback, long TextRevision, float Scale, TextLayoutResult Layout);
    private readonly ConditionalWeakTable<SceneObject, Cached> cache = new();
    public string? FontOverride
    {
        get => fontOverride;
        set { if (fontOverride == value) return; fontOverride = value; cache.Clear(); }
    }
    public float OutputScale { get; set; } = 1;
    public TextMetrics Measure(TextMeasureRequest request)
    {
        var result = request.Owner is { } owner ? Layout(owner) : new TextLayout(fonts).Layout(
            [new TextRun(request.Text, new() { FontFamily = fontOverride ?? request.FontName, Size = Math.Max(1, Math.Abs(request.FontHeight)) })],
            new(Math.Max(1, request.Width), LineSpacing: request.LineSpace, OutputScale: OutputScale));
        int visible = request.Owner?.TextPlayback is { } playback ? result.VisibleCount(playback.GlyphIndex) : result.RevealCount;
        var caret = result.GetCursor(visible);
        var line = result.Lines.LastOrDefault(l => l.StartIndex <= visible);
        return new((int)MathF.Round(caret.X), (int)MathF.Round(caret.Y),
            (int)MathF.Ceiling(line?.Height ?? Math.Max(1, Math.Abs(request.FontHeight))), (int)MathF.Ceiling(result.Size.Y))
        { Width = (int)MathF.Ceiling(result.Lines.Select(l => l.Width).DefaultIfEmpty(0).Max()) };
    }
    public TextLayoutResult Layout(SceneObject owner)
    {
        var playback = owner.TextPlayback;
        if (cache.TryGetValue(owner, out var old) && old.ObjectRevision == owner.Revision && old.Playback == playback && old.TextRevision == (playback?.LayoutRevision ?? 0) && old.Scale == OutputScale) return old.Layout;
        var style = Style(owner);
        var width = Math.Max(1, owner.Get(PropertyType.PR_WIDTH).AsInt());
        var fragments = playback is null ? [new TextRun(owner.Get(PropertyType.PR_TEXT).AsString(), style)] : Fragments(playback.Text, playback.LayoutGlyphs, style);
        var result = new TextLayout(fonts).Layout(fragments, new(width, LineSpacing: owner.Get(PropertyType.PR_LINESPACE).AsInt(), OutputScale: OutputScale)
        { Wrap = owner.Kind != SceneObjectKind.Caption });
        if (owner.Kind == SceneObjectKind.Caption)
        {
            // Captions have intrinsic dimensions; HA_* aligns shorter rows inside the longest one.
            float naturalWidth = result.Lines.Select(l => l.Width).DefaultIfEmpty(0).Max();
            int align = owner.Get(PropertyType.PR_HALIGN).AsInt();
            float Shift(int index)
            {
                var row = result.Lines.FirstOrDefault(l => index >= l.StartIndex && index < l.EndIndex);
                float space = naturalWidth - (row?.Width ?? naturalWidth);
                return align == 1 ? space / 2 : align == 2 ? space : 0;
            }
            result = new(result.Elements.Select(e => e with { Position = e.Position + new Vector2(Shift(e.RevealIndex), 0) }).ToArray(),
                result.Lines, result.Carets, result.OutputScale, new(naturalWidth, result.Size.Y));
        }
        if (playback is { DisplayOnly: false, Finished: false } && playback.Pages.Count > 0)
        {
            var page = playback.Pages[playback.PageIndex]; result = result.SliceTokens(page.Start, page.End);
        }
        cache.AddOrUpdate(owner, new(owner.Revision, playback, playback?.LayoutRevision ?? 0, OutputScale, result));
        return result;
    }
    public IReadOnlyList<int> PageBreaks(TextPageRequest request)
    {
        var height = request.Owner.Get(PropertyType.PR_HEIGHT).AsInt();
        if (height <= 0) return [];
        var fragments = Fragments(request.Text, request.Glyphs.Skip(request.Start).Take(request.End - request.Start), Style(request.Owner));
        var layout = new TextLayout(fonts).Layout(fragments, new(Math.Max(1, request.Owner.Get(PropertyType.PR_WIDTH).AsInt()),
            LineSpacing: request.Owner.Get(PropertyType.PR_LINESPACE).AsInt(), OutputScale: OutputScale));
        var breaks = new List<int>(); float top = 0;
        foreach (var line in layout.Lines)
        {
            if (line.Y > top && line.Y + line.Height - top > height)
            {
                var first = layout.Elements.FirstOrDefault(e => !e.IsRuby && e.RevealIndex >= line.StartIndex);
                if (first is not null && first.Fragment.SourceIndex > request.Start) breaks.Add(first.Fragment.SourceIndex);
                top = line.Y;
            }
        }
        return breaks.Distinct().ToArray();
    }
    public IReadOnlyList<int> RowStarts(TextPageRequest request)
    {
        var layout = new TextLayout(fonts).Layout(Fragments(request.Text, request.Glyphs.Skip(request.Start).Take(request.End - request.Start), Style(request.Owner)),
            new(Math.Max(1, request.Owner.Get(PropertyType.PR_WIDTH).AsInt()), LineSpacing: request.Owner.Get(PropertyType.PR_LINESPACE).AsInt(), OutputScale: OutputScale));
        return new[] { request.Start }.Concat(layout.Lines.Skip(1).Select(line => layout.Elements.FirstOrDefault(e => !e.IsRuby && e.RevealIndex >= line.StartIndex)?.Fragment.SourceIndex ?? request.End))
            .Where(i => i < request.End || i == request.Start).Distinct().ToArray();
    }
    public TextStyle Style(SceneObject owner)
    {
        int flags = owner.Get(PropertyType.PR_FONTSTYLE).AsInt();
        return new()
        {
            FontFamily = fontOverride ?? (owner.Get(PropertyType.PR_FONTNAME).AsString() is { Length: > 0 } name ? name : "MS Gothic"),
            Size = Math.Max(1, Math.Abs(owner.Get(PropertyType.PR_FONTHEIGHT).AsInt())),
            Color = Color(owner.Get(PropertyType.PR_FONTCOLOR).AsInt()),
            Bold = (flags & 1) != 0, Italic = (flags & 2) != 0, Underline = (flags & 4) != 0, Strikeout = (flags & 8) != 0,
            OutlineWidth = Math.Max(0, owner.Get(PropertyType.PR_FONTBORDER).AsInt()), OutlineColor = Color(owner.Get(PropertyType.PR_FONTBORDERCOLOR).AsInt()),
            ShadowOffset = new(Math.Max(0, owner.Get(PropertyType.PR_FONTSHADOW).AsInt())), ShadowColor = Color(owner.Get(PropertyType.PR_FONTSHADOWCOLOR).AsInt())
        };
    }
    public static TextColor Color(int bgr) => new((byte)bgr, (byte)(bgr >> 8), (byte)(bgr >> 16));
    private TextStyle Decorate(TextDecorator d, TextStyle basis)
    {
        // COMP-INT-02: disk fields -> TDecorate offsets -> FONT markup setters, verified in IDA.
        return basis with
        {
            FontFamily = fontOverride ?? (d.Unknown8.Text.Length > 0 ? d.Unknown8.Text : basis.FontFamily),
            Size = d.Unknown4 is > 0 and < 4096 ? d.Unknown4 : basis.Size,
            Color = d.Unknown2 == uint.MaxValue ? basis.Color : Color(unchecked((int)d.Unknown2)),
            OutlineColor = d.Unknown3 == uint.MaxValue ? basis.OutlineColor : Color(unchecked((int)d.Unknown3)),
            ShadowColor = d.Unknown11 == uint.MaxValue ? basis.ShadowColor : Color(unchecked((int)d.Unknown11)),
            Bold = (d.Unknown5 & 1) != 0, Italic = (d.Unknown5 & 2) != 0, Underline = (d.Unknown5 & 4) != 0, Strikeout = (d.Unknown5 & 8) != 0,
            OutlineWidth = d.Unknown7 < 256 ? d.Unknown7 : basis.OutlineWidth,
            ShadowOffset = d.Unknown10 < 256 ? new Vector2(d.Unknown10) : basis.ShadowOffset
        };
    }
    private List<TextFragment> Fragments(TpWord text, IEnumerable<PlayedGlyph> glyphs, TextStyle basis)
    {
        var result = new List<TextFragment>();
        foreach (var played in glyphs)
        {
            var glyph = played.Glyph;
            int decorator = glyph switch { CharacterGlyph c => c.Decorator, VariableGlyph v => v.Decorator, _ => -1 };
            var d = decorator >= 0 && decorator < text.Decorators.Count ? text.Decorators[decorator] : null;
            var style = d is null ? basis : Decorate(d, basis);
            var (linkIndex, linkName) = glyph switch
            {
                RealGlyph r => (r.Link, r.LinkName?.Text), VariableGlyph v => (v.Link, v.LinkName?.Text), _ => (-1, null)
            };
            var link = linkIndex >= 0 && linkIndex < text.Links.Count ? text.Links[linkIndex].Event.Text : linkName;
            TextFragment? fragment = glyph switch
            {
                CharacterGlyph c => new TextRun(c.Character.Text, style) { Ruby = d?.Ruby.Text },
                VariableGlyph { IsHistory: false } => new TextRun(played.Value ?? "", style) { Ruby = d?.Ruby.Text },
                ReturnGlyph { Kind: TextBreak.Line } => new ControlFragment(TextControl.Line),
                IndentGlyph => new ControlFragment(TextControl.Indent), UndentGlyph => new ControlFragment(TextControl.Undent),
                DivGlyph div => new ControlFragment(TextControl.Paragraph) { Alignment = (TextAlignment)div.Alignment, PaddingLeft = div.PaddingLeft, PaddingRight = div.PaddingRight, NoHeight = div.NoHeight != 0 },
                ImageGlyph image => Inline(image), _ => null
            };
            if (fragment is null) continue;
            fragment = fragment with { SourceIndex = played.LayoutIndex, Link = string.IsNullOrEmpty(link) ? null : link, ConditionId = glyph.Condition,
                CharacterDelay = TimeSpan.FromMilliseconds(glyph is RealGlyph real ? unchecked((int)real.TextSpeed) : 0) };
            if (fragment is TextRun indexed) fragment = indexed with { SourceIndices = Enumerable.Repeat(played.LayoutIndex, indexed.Text.Length).ToArray() };
            // Coalesce contiguous runs so UTF-16 pairs, combining marks and shared Ruby stay together.
            if (fragment is TextRun run && result.LastOrDefault() is TextRun previous && previous.Style == run.Style && previous.Ruby == run.Ruby && previous.Link == run.Link && previous.ConditionId == run.ConditionId)
                result[^1] = previous with { Text = previous.Text + run.Text, SourceIndices = previous.SourceIndices!.Concat(run.SourceIndices!).ToArray() };
            else result.Add(fragment);
        }
        return result;
    }
    private InlineImage? Inline(ImageGlyph image)
    {
        var pixels = media.Image(image.Source.Text);
        return pixels is null ? null : new(pixels, pixels.Width, pixels.Height)
        {
            HoverImage = media.Image(image.HoverSource?.Text ?? ""), DownImage = media.Image(image.DownSource?.Text ?? ""),
            Margins = new(image.MarginLeft, image.MarginTop, image.MarginRight, image.MarginBottom), Alignment = (InlineAlignment)image.Alignment
        };
    }
}
