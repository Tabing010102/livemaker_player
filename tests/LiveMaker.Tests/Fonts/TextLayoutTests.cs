using System.Numerics;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Text;

namespace LiveMaker.Tests.Fonts;

public sealed class TextLayoutTests
{
    private sealed class FixedMetrics : ITextMetrics
    {
        public TextMeasure Measure(string text, TextStyle style, float outputScale) => new(style.Size / 2, style.Size);
    }
    private static TextLayout Layout => new(new FixedMetrics());
    private static TextStyle Style => new() { Size = 20 };

    [Fact]
    public void WrapsGraphemesAndReturnsStableCaretsAndLinks()
    {
        var result = Layout.Layout([new TextRun("あ中😀e\u0301", Style) { Link = "next" }], new(20));
        Assert.Equal(4, result.RevealCount); Assert.Equal(2, result.Lines.Count);
        Assert.Equal(new Vector2(10, 0), result.GetCursor(1));
        Assert.Equal(new Vector2(20, 20), result.GetCursor(4));
        Assert.Equal("next", result.HitTestLink(new(1, 1), 1));
        Assert.Null(result.HitTestLink(new(1, 21), 1));
        Assert.Equal(.5f, TextLayoutResult.RevealOpacity(2, 2.5f));
    }

    [Fact]
    public void RubyReservesHeightAndInlineImagesHonorMargins()
    {
        var image = new InlineImage(new RgbaImage(1, 1, [255, 255, 255, 255]), 10, 30) { Margins = new(2, 3, 4, 5) };
        var result = Layout.Layout([new TextRun("漢字", Style) { Ruby = "かんじ" }, image], new(100));
        Assert.Equal(3, result.RevealCount);
        Assert.Equal(48, Assert.Single(result.Lines).Height);
        Assert.Equal(3, result.Elements.Count(e => e.IsRuby));
        var placed = result.Elements.Single(e => e.Fragment == image);
        Assert.Equal(new Vector2(22, 13), placed.Position);
    }

    [Fact]
    public void OptionalKinsokuAndParagraphAlignmentHaveExplicitBehavior()
    {
        var wrapped = Layout.Layout([new TextRun("漢字。次", Style)], new(20) { Kinsoku = true });
        Assert.Equal(3, wrapped.Lines[0].EndIndex);
        Assert.Equal(30, wrapped.Lines[0].Width);
        var centered = Layout.Layout([new ControlFragment(TextControl.Paragraph) { Alignment = TextAlignment.Center, PaddingLeft = 10, PaddingRight = 10 }, new TextRun("漢字", Style)], new(100));
        Assert.Equal(40, centered.Elements[0].Position.X);
        var hidden = Layout.Layout([new TextRun("hidden", Style) { Visible = false }], new(100));
        Assert.Equal(0, hidden.RevealCount);
    }

    [Fact]
    public void HangingIndentChangesFollowingLinesWithoutMovingThePrefix()
    {
        var result = Layout.Layout([new TextRun("「", Style), new ControlFragment(TextControl.Indent),
            new TextRun("あいう", Style), new ControlFragment(TextControl.Undent),
            new ControlFragment(TextControl.Line), new TextRun("次", Style)], new(30));
        Assert.Equal(0, result.Elements[0].Position.X);
        Assert.Equal(new Vector2(10, 20), result.Elements[3].Position);
        Assert.Equal(new Vector2(0, 40), result.Elements[4].Position);
    }
}
