using System.Numerics;
using System.Runtime.CompilerServices;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;

namespace LiveMaker.Media.Text;

/// <summary>One layout serves rendering and VM caret properties, without replaying expressions or notifications.</summary>
public sealed partial class VmTextMeasurer(FontProvider fonts, GameMediaCache media, string? fontOverride = null) : ITextMeasurer
{
    private sealed record Cached(long ObjectRevision, TextPlayback? Playback, long TextRevision, float Scale, TextLayoutResult Layout);
    private readonly ConditionalWeakTable<SceneObject, Cached> cache = new();
    public string? FontOverride
    {
        get => fontOverride;
        set { if (fontOverride == value) return; fontOverride = value; ClearLayouts(); }
    }
    public float OutputScale { get; set; } = 1;
    public int FontScale
    {
        get; private set { if (field == value) return; field = value; ClearLayouts(); }
    } = 100;
    public void SetFontScale(int percent) => FontScale = percent is >= 50 and <= 200 ? percent : throw new ArgumentOutOfRangeException(nameof(percent));
    private TextStyle Resolve(TextStyle raw)
    {
        float factor = FontScale / 100f;
        return raw with { ScriptFont = raw.FontFamily, FontFamily = fontOverride ?? raw.FontFamily, Size = raw.Size * factor, UserScale = factor,
            OutlineWidth = raw.OutlineWidth * factor, ShadowOffset = raw.ShadowOffset * factor, LetterSpacing = raw.LetterSpacing * factor };
    }
    private float LineScale(TextStyle style) => fonts.PixelFont(style) is null ? style.UserScale : 1;
    public float LineSpace(SceneObject owner) => owner.Get(PropertyType.PR_LINESPACE).AsInt() * LineScale(Style(owner));
    private TextLayoutOptions Options(SceneObject owner, TextStyle style) => new(Math.Max(1, owner.Get(PropertyType.PR_WIDTH).AsInt()),
        LineSpacing: owner.Get(PropertyType.PR_LINESPACE).AsInt() * LineScale(style), OutputScale: OutputScale)
        { EmptyLineHeight = fonts.EmptyRowHeight(style), Wrap = owner.Kind != SceneObjectKind.Caption };
    public TextMetrics Measure(TextMeasureRequest request)
    {
        if (request.Owner is not { } owner) return MeasureRun(request);
        var result = Layout(owner);
        var playback = owner.TextPlayback;
        int visible = playback is null ? result.RevealCount : result.VisibleCount(playback.GlyphIndex);
        var caret = result.GetCursor(visible);
        var line = result.Lines.LastOrDefault(l => l.StartIndex <= visible);
        if (playback is { DisplayOnly: false } && result.Lines.Count > 0)
        {
            line = result.Lines.FirstOrDefault(l => l.LastToken >= playback.GlyphIndex) ?? result.Lines[^1];
            if (line.StartIndex == line.EndIndex) caret = new(0, line.Y);
            else if (visible == line.EndIndex && visible < result.RevealCount && result.Elements.LastOrDefault(e => !e.IsRuby && e.RevealIndex == visible - 1) is { } last)
                caret = last.Position + new Vector2(last.Size.X, 0);
        }
        return new((int)MathF.Round(caret.X), (int)MathF.Round(caret.Y),
            (int)MathF.Ceiling(line?.Height ?? Math.Max(1, Math.Abs(request.FontHeight))), (int)MathF.Ceiling(result.Size.Y))
        { Width = (int)MathF.Ceiling(result.Lines.Select(l => l.Width).DefaultIfEmpty(0).Max()) };
    }
    private TextMetrics MeasureRun(TextMeasureRequest request)
    {
        var style = request.StyleOwner is { } owner ? Style(owner) : Resolve(new() { FontFamily = string.IsNullOrEmpty(request.FontName) ? "MS Gothic" : request.FontName, Size = Math.Max(1, Math.Abs(request.FontHeight)) });
        var options = request.StyleOwner?.Kind == SceneObjectKind.Menu && request.Width == int.MaxValue && request.LineSpace == 0
            ? NaturalMenuOptions(style) : new(Math.Max(1, request.Width), LineSpacing: request.LineSpace * LineScale(style), OutputScale: OutputScale)
                { EmptyLineHeight = fonts.EmptyRowHeight(style) };
        var run = GetRun(new(request.Text, style, options));
        return run.Layout.Lines.Count == 0 ? run.Metrics with { LineHeight = Math.Max(1, Math.Abs(request.FontHeight)) } : run.Metrics;
    }
    public TextLayoutResult Layout(SceneObject owner)
    {
        CheckLayoutGeneration();
        var playback = owner.TextPlayback;
        if (cache.TryGetValue(owner, out var old) && old.ObjectRevision == owner.Revision && old.Playback == playback && old.TextRevision == (playback?.LayoutRevision ?? 0) && old.Scale == OutputScale) return old.Layout;
        var style = Style(owner);
        var fragments = playback is null ? [new TextRun(owner.Get(PropertyType.PR_TEXT).AsString(), style)] : Fragments(playback.Text, playback.LayoutGlyphs, style);
        var result = new TextLayout(fonts).Layout(fragments, Options(owner, style));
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
        var layout = LayoutRange(request);
        var breaks = new List<int>(); float top = 0;
        foreach (var line in layout.Lines)
        {
            if (line.Y > top && line.Y + line.Height - top > height)
            {
                if (line.FirstToken > request.Start) breaks.Add(line.FirstToken);
                top = line.Y;
            }
        }
        return breaks.Distinct().ToArray();
    }
    public IReadOnlyList<int> RowStarts(TextPageRequest request)
    {
        var layout = LayoutRange(request);
        return new[] { request.Start }.Concat(layout.Lines.Skip(1).Select(line => line.FirstToken))
            .Where(i => i < request.End || i == request.Start).Distinct().ToArray();
    }
    private TextLayoutResult LayoutRange(TextPageRequest request)
    {
        var style = Style(request.Owner);
        return new TextLayout(fonts).Layout(Fragments(request.Text, request.Glyphs.Skip(request.Start).Take(request.End - request.Start), style), Options(request.Owner, style));
    }
    public TextStyle Style(SceneObject owner)
    {
        int flags = owner.Get(PropertyType.PR_FONTSTYLE).AsInt();
        return Resolve(new()
        {
            FontFamily = owner.Get(PropertyType.PR_FONTNAME).AsString() is { Length: > 0 } name ? name : "MS Gothic",
            FixedPitch = owner.Kind == SceneObjectKind.Message ? owner.Get(PropertyType.PR_FONTCHANGEABLED).AsBool() : null,
            Size = Math.Max(1, Math.Abs(owner.Get(PropertyType.PR_FONTHEIGHT).AsInt())),
            Color = Color(owner.Get(PropertyType.PR_FONTCOLOR).AsInt()),
            Bold = (flags & 1) != 0, Italic = (flags & 2) != 0, Underline = (flags & 4) != 0, Strikeout = (flags & 8) != 0,
            OutlineWidth = Math.Max(0, owner.Get(PropertyType.PR_FONTBORDER).AsInt()), OutlineColor = Color(owner.Get(PropertyType.PR_FONTBORDERCOLOR).AsInt()),
            ShadowOffset = new(Math.Max(0, owner.Get(PropertyType.PR_FONTSHADOW).AsInt())), ShadowColor = Color(owner.Get(PropertyType.PR_FONTSHADOWCOLOR).AsInt())
        });
    }
    public static TextColor Color(int bgr) => new((byte)bgr, (byte)(bgr >> 8), (byte)(bgr >> 16));
    private TextStyle Decorate(TextDecorator d, TextStyle basis)
    {
        // COMP-INT-02: disk fields -> TDecorate offsets -> FONT markup setters, verified in IDA.
        return basis with
        {
            ScriptFont = d.Unknown8.Text.Length > 0 ? d.Unknown8.Text : basis.ScriptFont,
            FontFamily = fontOverride ?? (d.Unknown8.Text.Length > 0 ? d.Unknown8.Text : basis.FontFamily),
            Size = d.Unknown4 is > 0 and < 4096 ? d.Unknown4 * basis.UserScale : basis.Size,
            Color = d.Unknown2 == uint.MaxValue ? basis.Color : Color(unchecked((int)d.Unknown2)),
            OutlineColor = d.Unknown3 == uint.MaxValue ? basis.OutlineColor : Color(unchecked((int)d.Unknown3)),
            ShadowColor = d.Unknown11 == uint.MaxValue ? basis.ShadowColor : Color(unchecked((int)d.Unknown11)),
            Bold = (d.Unknown5 & 1) != 0, Italic = (d.Unknown5 & 2) != 0, Underline = (d.Unknown5 & 4) != 0, Strikeout = (d.Unknown5 & 8) != 0,
            OutlineWidth = d.Unknown7 < 256 ? d.Unknown7 * basis.UserScale : basis.OutlineWidth,
            ShadowOffset = d.Unknown10 < 256 ? new Vector2(d.Unknown10 * basis.UserScale) : basis.ShadowOffset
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
