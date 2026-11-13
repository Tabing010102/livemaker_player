using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;

namespace LiveMaker.Tests.Lsb;

public sealed class PageSegmenterTests
{
    private static LsbString S(string text) => LsbString.FromText(text, LsbFormatTests.Encoding);
    private static CharacterGlyph C(string text) => new(S(text));

    [Fact]
    public void PrefixBodySuffixAndSeparatorsHaveStableHalfOpenRanges()
    {
        var word = new TpWord();
        word.Glyphs.AddRange([
            new EventGlyph(S("SETUP")), new VariableGlyph(true) { Expression = S("history") },
            new VariableGlyph { Expression = S("value") }, C("A"), new ReturnGlyph(TextBreak.Line), C("B"),
            new ImageGlyph(S("icon.gal")), new EventGlyph(S("AFTER")), new ReturnGlyph(TextBreak.Page),
            new EventGlyph(S("EMPTY")), new ReturnGlyph(TextBreak.Clear), C("C"), new ReturnGlyph(TextBreak.Line)
        ]);
        var pages = TextPageSegmenter.Split(word);
        Assert.Equal(3, pages.Count);
        Assert.Equal(new GlyphRange(0, 2), pages[0].Prefix);
        Assert.Equal(new GlyphRange(2, 7), pages[0].Body);
        Assert.Equal(new GlyphRange(7, 8), pages[0].Suffix);
        Assert.Equal(8, pages[0].SeparatorIndex);
        Assert.True(pages[0].NeedsPlaceholders);
        Assert.False(pages[1].ShouldExport);
        Assert.Equal(10, pages[1].SeparatorIndex);
        Assert.Equal(new GlyphRange(11, 12), pages[2].Body);
        Assert.Equal(new GlyphRange(12, 13), pages[2].Suffix);
        Assert.False(pages[2].NeedsPlaceholders);
        Assert.Null(pages[2].SeparatorIndex);
    }

    [Fact]
    public void InlineControlsNeedPlaceholdersButOuterControlsDoNot()
    {
        var word = new TpWord();
        word.Glyphs.AddRange([new EventGlyph(S("BEFORE")), C("A"), new ReturnGlyph(TextBreak.Line), C("B"), new EventGlyph(S("AFTER"))]);
        Assert.False(Assert.Single(TextPageSegmenter.Split(word)).NeedsPlaceholders);
        word.Glyphs.Insert(2, new EventGlyph(S("\u0001EVENT")));
        Assert.True(Assert.Single(TextPageSegmenter.Split(word)).NeedsPlaceholders);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NameLookupDoesNotTreatEndAsAnEventNamespace(bool endBatch)
    {
        var word = new TpWord();
        word.Glyphs.AddRange([
            new EventGlyph(S((endBatch ? "\x01" : "") + "NAMELABEL\r\nモブ\\301\r\n")),
            new VariableGlyph(true) { Expression = S("DBDirectGetStr(\"names\",\"画像\",\"モブ\\301.gal\",FALSE,FALSE,\"文字列\",\"\")") },
            C("A")
        ]);
        var name = Assert.Single(Assert.Single(TextPageSegmenter.Split(word)).Names);
        Assert.Equal(@"モブ\301", name.Key);
        Assert.Equal(NameCrossCheck.Match, name.CrossCheck);
        word.Glyphs[0] = new EventGlyph(S("\x01NAMELABEL\r\n"));
        Assert.Empty(Assert.Single(TextPageSegmenter.Split(word)).Names);
    }

    [Fact]
    public void HistoryMismatchIsReportedWithoutInventingAName()
    {
        var word = new TpWord();
        word.Glyphs.AddRange([
            new EventGlyph(S("NAMELABEL\nAlice")),
            new VariableGlyph(true) { Expression = S("DBDirectGetStr(\"names\",\"画像\",\"Bob.gal\")") }, C("A")
        ]);
        var name = Assert.Single(Assert.Single(TextPageSegmenter.Split(word)).Names);
        Assert.Equal("Alice", name.Key);
        Assert.Equal(NameCrossCheck.Mismatch, name.CrossCheck);
        word.Glyphs.RemoveAt(0);
        Assert.Empty(Assert.Single(TextPageSegmenter.Split(word)).Names);
    }
}
