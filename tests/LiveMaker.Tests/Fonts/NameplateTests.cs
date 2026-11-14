using LiveMaker.Core.Imaging;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Text;
using LiveMaker.Media;
using LiveMaker.Media.Text;

namespace LiveMaker.Tests.Fonts;

public sealed class NameplateTests
{
    [Fact]
    public void LanguageRevisionReleasesUploadedBaseImagesAndControlCells()
    {
        using var directory = new Localization.LocalizationTemporaryDirectory();
        using var files = GameFileSystem.Open(directory.Path);
        using var stream = new MemoryStream(); StandardImageCodec.WritePng(new(2, 1, [255, 0, 0, 255, 0, 255, 0, 255]), stream);
        files.WriteAllBytes("mem:states.png", stream.ToArray());
        var released = new List<RgbaImage>(); var cache = new GameMediaCache(files, LmEncoding.Cp932) { ImageInvalidated = released.Add };
        var original = cache.Image("mem:states.png")!; var first = cache.StripImage("mem:states.png", 2, 0)!; var second = cache.StripImage("mem:states.png", 2, 1)!;
        files.SetLanguage("zh"); var reloaded = cache.Image("mem:states.png")!;
        Assert.Equal(3, released.Count); Assert.Contains(original, released); Assert.Contains(first, released); Assert.Contains(second, released);
        Assert.NotSame(original, reloaded); Assert.Equal(original.Pixels, reloaded.Pixels);
        cache.Image("mem:states.png"); Assert.Equal(3, released.Count);
    }

    [Fact]
    public void CpuNameplatePreservesBorderAndFitsChineseTextInsideOriginalDimensions()
    {
        var catalog = SystemFontCatalog.ScanSystem(); if (catalog.Find("Microsoft YaHei") is null) Assert.Skip("Requires Microsoft YaHei.");
        using var fonts = new FontProvider(catalog);
        var pixels = new byte[130 * 30 * 4];
        for (int y = 0; y < 30; y++) for (int x = 0; x < 130; x++)
        { int p = (y * 130 + x) * 4; pixels[p + 3] = 255; if (x < 8 || x >= 122 || y < 5 || y >= 25) pixels[p] = 200; }
        var template = new RgbaImage(130, 30, pixels); var renderer = new NameplateRenderer(fonts);
        var image = renderer.Render("合成中文名字测试", template, new() { Color = new(160, 180, 255) });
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
