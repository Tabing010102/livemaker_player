using FontStashSharp.Rasterizers.StbTrueTypeSharp;
using LiveMaker.Media.Text;

namespace LiveMaker.Tests.Fonts;

public sealed class FontTests
{
    [Fact]
    public void FindsLocalizedNamesAndEveryTtcFace()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows font fixture test.");
        var catalog = new SystemFontCatalog();
        foreach (string file in new[] { "msgothic.ttc", "msyh.ttc" })
            catalog.AddFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file));
        Assert.Empty(catalog.Diagnostics);
        Assert.Equal(5, catalog.Faces.Count());
        Assert.Equal(catalog.Find("MS Gothic"), catalog.Find("ＭＳ ゴシック"));
        Assert.Equal(catalog.Find("Microsoft YaHei"), catalog.Find("微软雅黑"));
        foreach (var face in catalog.Faces)
        {
            byte[] sfnt = face.Load(); TtcSplitter.Validate(sfnt);
            using var source = new StbTrueTypeSharpLoader(new StbTrueTypeSharpSettings()).Load(sfnt);
            Assert.NotNull(source.GetGlyphId('中')); Assert.NotNull(source.GetGlyphId('あ'));
            Assert.Null(source.GetGlyphId(0x10ffff));
        }
    }

    [Fact]
    public void OutputScaleChangesRasterSizeAndFallbackKeepsMissingGlyphs()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows font fixture test.");
        var catalog = new SystemFontCatalog();
        foreach (string file in new[] { "arial.ttf", "msyh.ttc", "msgothic.ttc" })
            catalog.AddFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file));
        using var fonts = new FontProvider(catalog, ["Microsoft YaHei"]);
        var style = new TextStyle { FontFamily = "Arial", Size = 24 };
        Assert.Equal(24, fonts.GetFont(style, 1).FontSize);
        Assert.Equal(48, fonts.GetFont(style, 2).FontSize);
        float expected = fonts.Measure("中", style with { FontFamily = "Microsoft YaHei" }, 2).Advance;
        Assert.Equal(expected, fonts.Measure("中", style, 2).Advance);
        Assert.True(expected > 8);
        Assert.InRange(Math.Abs(fonts.Measure("日", style, 1).Advance - fonts.Measure("日", style, 2).Advance), 0, 1);
    }

    [Fact]
    public void RejectsMalformedFontOffsets() => Assert.Throws<InvalidDataException>(() => TtcSplitter.Faces("ttcf"u8.ToArray()));
}
