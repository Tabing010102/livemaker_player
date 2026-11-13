using System.Text;
using LiveMaker.Core.Text;

namespace LiveMaker.Tests.Text;

public sealed class EncodingTests
{
    [Theory]
    [InlineData("cp932")]
    [InlineData("CP932")]
    [InlineData("932")]
    [InlineData("shift_jis")]
    public void CommonCp932NamesAreAccepted(string name)
    {
        Assert.Equal(932, new LmEncoding(name).GameEncoding.CodePage);
    }

    [Fact]
    public void ResourcesUseBomOrExplicitGameEncoding()
    {
        var cp932 = new LmEncoding();
        Assert.Equal("日本語", cp932.DecodeText([0x93, 0xFA, 0x96, 0x7B, 0x8C, 0xEA]));
        Assert.Equal("汉语", cp932.DecodeText([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("汉语")]));
        Assert.Equal("汉语", cp932.DecodeText([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("汉语")]));
        Assert.Equal("汉语", cp932.DecodeText([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("汉语")]));
        Assert.Equal("汉语", cp932.DecodeText([0xFF, 0xFE, 0, 0, .. Encoding.UTF32.GetBytes("汉语")]));
        var gbk = new LmEncoding("gbk");
        Assert.Equal("汉语", gbk.DecodeText([0xBA, 0xBA, 0xD3, 0xEF]));
        // These bytes also form valid UTF-8, but BOM-less resources must remain CP932.
        Assert.Equal("ﾂｩ", cp932.DecodeText([0xC2, 0xA9]));
    }

    [Fact]
    public void XmlUsesItsDeclarationIndependentlyOfGameEncoding()
    {
        var bytes = new LmEncoding().Encode("<?xml version=\"1.0\" encoding=\"Shift_JIS\"?><menu>日本語</menu>");
        Assert.Equal("日本語", LmEncoding.DecodeXml(bytes).Root!.Value);
        Assert.Equal("汉语", LmEncoding.DecodeXml("<menu>汉语</menu>"u8).Root!.Value);
        var gbk = new LmEncoding("gbk");
        Assert.Equal("汉语", LmEncoding.DecodeXml(gbk.Encode("<?xml version=\"1.0\" encoding=\"gbk\"?><m>汉语</m>")).Root!.Value);
    }
}
