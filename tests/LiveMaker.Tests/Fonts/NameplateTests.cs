using LiveMaker.Core.Imaging;
using LiveMaker.Media.Text;

namespace LiveMaker.Tests.Fonts;

public sealed class NameplateTests
{
    [Fact]
    public void CpuNameplatePreservesBorderAndFitsChineseTextInsideOriginalDimensions()
    {
        var catalog = SystemFontCatalog.ScanSystem(); if (catalog.Find("Microsoft YaHei") is null) Assert.Skip("Requires Microsoft YaHei.");
        using var fonts = new FontProvider(catalog);
        var pixels = new byte[130 * 30 * 4];
        for (int y = 0; y < 30; y++) for (int x = 0; x < 130; x++)
        { int p = (y * 130 + x) * 4; pixels[p + 3] = 255; if (x < 8 || x >= 122 || y < 5 || y >= 25) pixels[p] = 200; }
        var template = new RgbaImage(130, 30, pixels); var renderer = new NameplateRenderer(fonts);
        var image = renderer.Render("赫蕾涅司祭长", template, new() { Color = new(160, 180, 255) });
        Assert.Equal((130, 30), (image.Width, image.Height)); int changed = 0;
        for (int y = 0; y < 30; y++) for (int x = 0; x < 130; x++)
        {
            int p = (y * 130 + x) * 4;
            if (x < 8 || x >= 122 || y < 5 || y >= 25) Assert.Equal(pixels.AsSpan(p, 4).ToArray(), image.Pixels.AsSpan(p, 4).ToArray());
            else if (!pixels.AsSpan(p, 4).SequenceEqual(image.Pixels.AsSpan(p, 4))) changed++;
        }
        Assert.True(changed > 80); Assert.Equal(pixels, template.Pixels);
        Assert.Throws<ArgumentException>(() => renderer.Render("名", template, new() { PaddingX = 65 }));
    }
}
