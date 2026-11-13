using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Lsb;

public sealed class TpWordTests
{
    [Theory]
    [InlineData(99)]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(102)]
    [InlineData(103)]
    [InlineData(104)]
    [InlineData(105)]
    public void ReferenceGlyphLayoutsRoundTrip(int version)
    {
        var bytes = File.ReadAllBytes(TestResources.FixturePath("lsb", $"all-glyphs-v{version}.tpword"));
        var word = TpWord.Read(bytes, LsbFormatTests.Encoding);
        Assert.Equal(bytes, word.Write());
        Assert.Equal(14, word.Glyphs.Count);
        Assert.Equal("ソ", Assert.IsType<CharacterGlyph>(word.Glyphs[0]).Character.Text);
        Assert.Equal("A", Assert.IsType<CharacterGlyph>(word.Glyphs[1]).Character.Text);
        Assert.Equal("ルビ", Assert.Single(word.Decorators).Ruby.Text);
        var variable = Assert.IsType<VariableGlyph>(word.Glyphs[10]);
        Assert.Equal(version < 102, variable.CompiledExpression is not null);
        Assert.Equal(version >= 102, variable.Expression is not null);
        Assert.Equal(version >= 104 ? 1 : 0, word.Conditions.Count);
        Assert.Equal(version >= 105 ? 1 : 0, word.Links.Count);
        var image = Assert.IsType<ImageGlyph>(word.Glyphs[12]);
        if (version >= 105) Assert.Equal((-1, 2, -3, 4), (image.MarginLeft, image.MarginRight, image.MarginTop, image.MarginBottom));
        Assert.IsType<UnknownGlyph>(word.Glyphs[^1]);
    }

    [Fact]
    public void PackedCharactersKeepByteOrderAndDuplicateMappings()
    {
        var word = new TpWord();
        word.Glyphs.Add(new CharacterGlyph(LsbString.FromBytes([0x87, 0x90], LsbFormatTests.Encoding)));
        var bytes = word.Write();
        Assert.Equal(new byte[] { 0x90, 0x87 }, bytes[26..28]);
        var restored = TpWord.Read(bytes, LsbFormatTests.Encoding);
        Assert.Equal("≒", Assert.IsType<CharacterGlyph>(restored.Glyphs[0]).Character.Text);
        Assert.Equal(bytes, restored.Write());
    }

    [Fact]
    public void EventEndFlagAndPayloadCanBeEditedIndependently()
    {
        var word = new TpWord();
        var original = LsbString.FromBytes([1, (byte)'E', 13, 10, 0x87, 0x90], LsbFormatTests.Encoding);
        var glyph = new EventGlyph(original);
        word.Glyphs.Add(glyph);
        Assert.True(glyph.EndBatch);
        Assert.Equal("E\r\n≒", glyph.Payload.Text);
        Assert.Equal(original.GetBytes(), glyph.OriginalBytes.ToArray());
        var data = word.Write();
        Assert.Equal(data, TpWord.Read(data, LsbFormatTests.Encoding).Write());
        glyph.EndBatch = false;
        var restored = Assert.IsType<EventGlyph>(TpWord.Read(word.Write(), LsbFormatTests.Encoding).Glyphs[0]);
        Assert.False(restored.EndBatch);
        Assert.Equal("E", restored.Name);
        Assert.Equal("≒", restored.GetParameter(1));
        glyph.Payload.Text = "OTHER";
        Assert.Equal("OTHER", Assert.IsType<EventGlyph>(TpWord.Read(word.Write(), LsbFormatTests.Encoding).Glyphs[0]).Name);
    }

    [Fact]
    public void EventParametersFollowDelphiTextRules()
    {
        var glyph = new EventGlyph(LsbString.FromText("\u0001EVENT\r\none\rtwo\n\nthree\r\n", LsbFormatTests.Encoding));
        Assert.Equal(new[] { "EVENT", "one", "two", "", "three" }, glyph.Parameters);
        Assert.Equal("", glyph.GetParameter(5));
        Assert.Equal("", glyph.GetParameter(-1));
        Assert.Equal(new[] { "NAMELABEL" }, EventGlyph.SplitParameters("NAMELABEL\r\n"));
        Assert.Equal(new[] { "EVENT", "" }, EventGlyph.SplitParameters("EVENT\r\n\r\n"));
        Assert.Equal(new[] { "EVENT", "arg" }, EventGlyph.SplitParameters("EVENT\rarg\0ignored"));
        Assert.Empty(EventGlyph.SplitParameters(""));
        Assert.True(new EventGlyph(LsbString.FromText("\x01", LsbFormatTests.Encoding)).IsBatchBoundaryOnly);
    }
}
