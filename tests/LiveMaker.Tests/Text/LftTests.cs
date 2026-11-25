using System.Text;
using LiveMaker.Core.Text;
using LiveMaker.Media.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Text;

public sealed class LftTests
{
    [Fact]
    public void DirectoryMetricsCp932AndPaddedRasterArePreserved()
    {
        var font = new LftFont(LftFixture.Create(), new LmEncoding().GameEncoding);
        Assert.Equal("Pixel Test", font.Name); Assert.Equal(8, font.Height); Assert.Equal(6, font.Ascent);
        Assert.Equal(2, font.GlyphCount); Assert.True(font.TryGlyph(new Rune('あ'), out var glyph));
        Assert.Equal(5, glyph.Advance); Assert.Equal(-1, glyph.BearingX); Assert.Equal(6, glyph.BearingY);
        Assert.Equal(new byte[] { 255, 128, 0, 0, 128, 255 }, glyph.Image!.Pixels.Where((_, i) => i % 4 == 3).ToArray());
        Assert.False(font.TryGlyph(new Rune('汉'), out _));
        using var fonts = new FontProvider(new()); fonts.AddPixelFont(font);
        Assert.Equal(10, fonts.Measure("ああ", new() { FontFamily = "Pixel Test", Size = 8 }, 2).Advance);
        Assert.Null(fonts.PixelFont(new() { FontFamily = "Pixel Test", Size = 9 }));
        Assert.Null(fonts.PixelFont(new() { FontFamily = "Pixel Test", Size = 8, Bold = true }));
    }
    [Fact]
    public void RejectsTruncationUnknownVersionAndInvalidGlyphOffsets()
    {
        byte[] bytes = LftFixture.Create();
        Assert.Throws<InvalidDataException>(() => new LftFont(bytes[..^1], Encoding.ASCII));
        bytes[14] = 101; Assert.Throws<NotSupportedException>(() => new LftFont(bytes, Encoding.ASCII));
        Assert.Throws<InvalidDataException>(() => new LftFont(LftFixture.Create(true), Encoding.ASCII));
    }
}
