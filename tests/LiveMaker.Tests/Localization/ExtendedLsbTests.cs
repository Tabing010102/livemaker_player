using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Localization;

public sealed class ExtendedLsbTests
{
    private static readonly System.Text.Encoding Encoding = new LmEncoding().GameEncoding;

    [Fact]
    public void AllCommandAndGlyphVersionsTranscodeWithoutMutatingLegacyModels()
    {
        for (var version = 103; version <= 117; version++)
        {
            var bytes = File.ReadAllBytes(TestResources.FixturePath("lsb", $"all-commands-v{version}.lsb"));
            bytes[4] = (byte)(version % 4 + 1);
            var script = LsbScript.Read(bytes, Encoding);
            var unicode = script.Write(LsbFileFormat.Utf8);
            Assert.Equal("LMU8"u8.ToArray(), unicode[..4]);
            var restored = LsbScript.Read(unicode, new LmEncoding("gbk").GameEncoding);
            Assert.Equal(LsbFileFormat.Utf8, restored.Format);
            Assert.Equal(bytes[4], restored.ParamType);
            Assert.Equal(unicode, restored.Write());
            Assert.Equal(bytes, script.Write());
        }
        for (var version = 99; version <= 105; version++)
        {
            var bytes = File.ReadAllBytes(TestResources.FixturePath("lsb", $"all-glyphs-v{version}.tpword"));
            var word = TpWord.Read(bytes, Encoding);
            var unicode = word.Write(true);
            var restored = TpWord.Read(unicode, Encoding, true);
            Assert.Equal(unicode, restored.Write());
            Assert.Equal(bytes, word.Write());
            Assert.Equal("ソ", Assert.IsType<CharacterGlyph>(restored.Glyphs[0]).Character.Text);
            Assert.Equal("ルビ", restored.Decorators[0].Ruby.Text);
        }
    }

    [Fact]
    public void UnicodeCharactersUseLittleEndianCodeUnitsIncludingSurrogatePairs()
    {
        var word = new TpWord { UnicodeCharacters = true };
        foreach (var unit in "汉𠀀") word.Glyphs.Add(new CharacterGlyph(LsbString.FromText(unit.ToString(), Encoding)));
        word.Glyphs.Add(new EventGlyph(LsbString.FromText("\x01事件\r\n汉𠀀", Encoding)));
        var bytes = word.Write();
        Assert.Equal(new byte[] { 0x49, 0x6c }, bytes[26..28]);
        var read = TpWord.Read(bytes, Encoding, true);
        Assert.Equal("汉𠀀", string.Concat(read.Glyphs.OfType<CharacterGlyph>().Select(c => c.Character.Text)));
        Assert.Equal("汉𠀀", Assert.IsType<EventGlyph>(read.Glyphs[^1]).GetParameter(1));
        Assert.True(Assert.IsType<EventGlyph>(read.Glyphs[^1]).EndBatch);
        Assert.IsType<CharacterGlyph>(word.Glyphs[2]).TextSpeed = 1;
        Assert.Throws<InvalidDataException>(() => word.Write());
        Assert.IsType<CharacterGlyph>(word.Glyphs[2]).TextSpeed = 0;
        word.Glyphs.RemoveAt(2);
        Assert.Throws<InvalidDataException>(() => word.Write());
    }
}
