using System.Diagnostics;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Media;

public sealed class GalTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("bg.gal", 4, 3, 1)]
    [InlineData("render/pic.gal", 16, 8, 1)]
    [InlineData("evt10/anim.gal", 16, 8, 3)]
    [InlineData("evt14/anim.gal", 16, 8, 3)]
    public void ReadsSyntheticFrames(string name, int width, int height, int frames)
    {
        byte[] bytes = File.ReadAllBytes(TestResources.FixturePath(name));
        Assert.Throws<InvalidDataException>(() => GalDecoder.Decode(bytes));
        if (frames > 1)
        {
            // livenyan's generator inserts this deliberately invalid record between frames 1 and 2.
            // Remove only the known fixture corruption, never scan/resynchronize real GAL inputs.
            ReadOnlySpan<byte> junk = [5, 0, 0, 0, (byte)'j', (byte)'u', (byte)'n', (byte)'k', (byte)'!'];
            int offset = bytes.AsSpan().IndexOf(junk);
            Assert.True(offset > 0);
            bytes = [.. bytes.AsSpan(0, offset), .. bytes.AsSpan(offset + junk.Length)];
            foreach (string marker in new[] { "Frame1", "Frame2" })
            {
                int start = bytes.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(marker)) - 4;
                bytes = [.. bytes.AsSpan(0, start), .. new byte[8], .. bytes.AsSpan(start)];
            }
        }
        // The reference generator also omits the two v104+ rectangle counts after every frame.
        bytes = [.. bytes, .. new byte[8]];
        var gal = GalDecoder.Decode(bytes);
        Assert.Equal(width, gal.Width); Assert.Equal(height, gal.Height); Assert.Equal(frames, gal.Frames.Count);
        if (frames > 1) Assert.Equal(new[] { 67, 233, 67 }, gal.Frames.Select(f => f.DelayMilliseconds));
    }

    [Fact]
    public void PaletteBlocksMatchReference()
    {
        var gal = GalDecoder.Decode(File.ReadAllBytes(TestResources.FixturePath("pal_blocks.galx")));
        Assert.Equal(File.ReadAllBytes(TestResources.FixturePath("pal_blocks.rgba")), gal.Frames[0].Composite.Pixels);
    }

    [Fact]
    public void RgbaRoundTripIncludesInvisibleColorsAndRowPadding()
    {
        byte[] pixels = new byte[7 * 3 * 4];
        new Random(914).NextBytes(pixels);
        pixels[3] = 0; pixels[7] = 255;
        var source = new RgbaImage(7, 3, pixels);
        var gal = GalDecoder.Decode(GalEncoder.Encode(source));
        Assert.Equal(pixels, gal.Frames[0].Composite.Pixels);
        using var png = new MemoryStream();
        StandardImageCodec.WritePng(source, png);
        Assert.Equal(pixels, StandardImageCodec.Decode(png.ToArray()).Pixels);
    }

    [Fact]
    public void DecodesEverySampleImage() => DecodeDirectory(TestResources.SampleExtractDirectory, 2319, 24);

    [Fact]
    public void DecodesEveryOfficialImage() => DecodeDirectory(TestResources.OfficialDirectory, 362, 0);

    private void DecodeDirectory(string directory, int expectedGal, int expectedJpeg)
    {
        var failures = new List<string>();
        int count = 0, jpeg = 0;
        long galTicks = 0;
        var watch = Stopwatch.StartNew();
        foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            string extension = Path.GetExtension(path);
            try
            {
                if (extension.Equals(".gal", StringComparison.OrdinalIgnoreCase))
                {
                    long start = Stopwatch.GetTimestamp();
                    var gal = GalDecoder.Decode(File.ReadAllBytes(path));
                    galTicks += Stopwatch.GetTimestamp() - start;
                    Assert.NotEmpty(gal.Frames);
                    count++;
                }
                else if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase))
                {
                    StandardImageCodec.Decode(File.ReadAllBytes(path)); jpeg++;
                }
            }
            catch (Exception exception) { failures.Add($"{Path.GetRelativePath(directory, path)}: {exception.Message}"); }
        }
        output.WriteLine($"Decoded {count} GAL + {jpeg} JPEG in {watch.Elapsed.TotalSeconds:F3}s");
        output.WriteLine($"GAL-only read + full decode + composition: {(double)galTicks / Stopwatch.Frequency:F3}s");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(30)) + $"\nTotal failures: {failures.Count}");
        Assert.Equal(expectedGal, count); Assert.Equal(expectedJpeg, jpeg);
    }
}
