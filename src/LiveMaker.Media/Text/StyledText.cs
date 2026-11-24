using System.Numerics;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Media.Text;

public readonly record struct TextColor(byte R, byte G, byte B, byte A = 255)
{
    public static TextColor White => new(255, 255, 255);
    public static TextColor Black => new(0, 0, 0);
}

public sealed record TextStyle
{
    public string FontFamily { get; init; } = "MS Gothic";
    // Only game vectors have an authored GDI cell; UI/LiveCinema use their own metrics.
    public string? ScriptFont { get; init; }
    public float UserScale { get; init; } = 1;
    public bool? FixedPitch { get; init; } // TpWord PR_FONTCHANGEABLED; null for other controls
    public float Size { get; init; } = 24;
    public TextColor Color { get; init; } = TextColor.White;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikeout { get; init; }
    public float LetterSpacing { get; init; }
    public float OutlineWidth { get; init; }
    public TextColor OutlineColor { get; init; } = TextColor.Black;
    public Vector2 ShadowOffset { get; init; }
    public TextColor ShadowColor { get; init; } = TextColor.Black;
}

public enum TextAlignment { Left, Center, Right }
public enum InlineAlignment { Top, Center, Bottom }
public enum TextControl { Line, Page, Clear, Pause, Indent, Undent, Paragraph, Event }
public readonly record struct TextMargins(float Left = 0, float Top = 0, float Right = 0, float Bottom = 0);

/// <summary>VM-independent resolved fragments. Source/condition/speed metadata survives layout.</summary>
public abstract record TextFragment
{
    public int SourceIndex { get; init; } = -1;
    public int EndSourceIndex { get; init; } = -1;
    public int ConditionId { get; init; } = -1;
    public string? Link { get; init; }
    public TimeSpan CharacterDelay { get; init; }
    public bool Visible { get; init; } = true;
}

public sealed record TextRun(string Text, TextStyle Style) : TextFragment
{
    public string? Ruby { get; init; }
    public TextStyle? RubyStyle { get; init; }
    public IReadOnlyList<int>? SourceIndices { get; init; }
}

public sealed record InlineImage(RgbaImage Image, float Width, float Height) : TextFragment
{
    public RgbaImage? HoverImage { get; init; }
    public RgbaImage? DownImage { get; init; }
    public TextMargins Margins { get; init; }
    public InlineAlignment Alignment { get; init; } = InlineAlignment.Bottom;
}

public sealed record ControlFragment(TextControl Control) : TextFragment
{
    public TextAlignment Alignment { get; init; }
    public float PaddingLeft { get; init; }
    public float PaddingRight { get; init; }
    public bool NoHeight { get; init; }
    public string? Payload { get; init; }
}

public readonly record struct TextMeasure(float Advance, float Height);
public interface ITextMetrics { TextMeasure Measure(string text, TextStyle style, float outputScale); }
public sealed record TextLayoutOptions(float Width, float LineHeight = 0, float LineSpacing = 0, float OutputScale = 1)
{
    public bool Wrap { get; init; } = true;
    public float EmptyLineHeight { get; init; } = 24;
    // The local manual does not specify a kinsoku table. This is an explicit optional policy.
    public bool Kinsoku { get; init; }
    public string ProhibitedLineStart { get; init; } = "、。，．？！)]｝〕〉》」』】ぁぃぅぇぉっゃゅょァィゥェォッャュョー";
    public string ProhibitedLineEnd { get; init; } = "([｛〔〈《「『【";
}

public sealed record PositionedTextElement(TextFragment Fragment, string Text, TextStyle? Style,
    Vector2 Position, Vector2 Size, int RevealIndex, bool IsRuby = false);
public sealed record TextLineInfo(float Y, float Height, float Width, int StartIndex, int EndIndex)
{
    // Inclusive layout-token range. A hard return belongs to the row it terminates,
    // even when both reveal indices are identical (nothing to draw on that row).
    public int FirstToken { get; init; } = -1;
    public int LastToken { get; init; } = -1;
}

public sealed class TextLayoutResult(IReadOnlyList<PositionedTextElement> elements, IReadOnlyList<TextLineInfo> lines,
    IReadOnlyList<Vector2> carets, float outputScale, Vector2 size)
{
    public IReadOnlyList<PositionedTextElement> Elements { get; } = elements;
    public IReadOnlyList<TextLineInfo> Lines { get; } = lines;
    public IReadOnlyList<Vector2> Carets { get; } = carets;
    public float OutputScale { get; } = outputScale;
    public Vector2 Size { get; } = size;
    public int RevealCount => Carets.Count - 1;
    public int VisibleCount(int tokenCursor) => Elements.Where(e => !e.IsRuby && Math.Max(e.Fragment.SourceIndex, e.Fragment.EndSourceIndex) < tokenCursor)
        .Select(e => e.RevealIndex + 1).DefaultIfEmpty(0).Max();
    public TextLayoutResult SliceTokens(int start, int end)
    {
        var body = Elements.Where(e => !e.IsRuby && e.Fragment.SourceIndex >= start && e.Fragment.SourceIndex < end).ToArray();
        var lines = Lines.Where(l => l.FirstToken < end && l.LastToken >= start).ToArray();
        if (lines.Length == 0) return new([], [], [Vector2.Zero], OutputScale, new(Size.X, 0));
        int first = body.Length == 0 ? lines[0].StartIndex : body[0].RevealIndex, last = body.Length == 0 ? first : body[^1].RevealIndex + 1;
        float top = lines[0].Y;
        var elements = Elements.Where(e => e.RevealIndex >= first && e.RevealIndex < last)
            .Select(e => e with { Position = e.Position - new Vector2(0, top), RevealIndex = e.RevealIndex - first }).ToArray();
        var carets = Carets.Skip(first).Take(last - first + 1).Select(p => p - new Vector2(0, top)).ToArray();
        if (body.Length == 0) carets[0] = Vector2.Zero;
        else if (last < RevealCount) carets[^1] = body[^1].Position + new Vector2(body[^1].Size.X, -top);
        return new(elements, lines.Select(l => l with { Y = l.Y - top, StartIndex = Math.Max(0, l.StartIndex - first), EndIndex = Math.Min(last, l.EndIndex) - first }).ToArray(),
            carets, OutputScale, new(Size.X, lines[^1].Y + lines[^1].Height - top));
    }
    public Vector2 GetCursor(int visibleElements) => Carets[Math.Clamp(visibleElements, 0, RevealCount)];
    public string? HitTestLink(Vector2 point, int visibleElements = int.MaxValue) => Elements.LastOrDefault(e =>
        !e.IsRuby && e.RevealIndex < visibleElements && point.X >= e.Position.X && point.Y >= e.Position.Y &&
        point.X < e.Position.X + e.Size.X && point.Y < e.Position.Y + e.Size.Y)?.Fragment.Link;
    public static float RevealOpacity(int index, float progress) => Math.Clamp(progress - index, 0, 1);
}
