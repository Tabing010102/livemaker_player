using System.Buffers.Binary;
using FontStashSharp.Interfaces;
using FontStashSharp.Rasterizers.StbTrueTypeSharp;
using LiveMaker.Media.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Fonts;

public sealed class FontStorageTests
{
    [Theory]
    [InlineData("msgothic.ttc")]
    [InlineData("msyh.ttc")]
    [InlineData("arialbi.ttf")]
    [InlineData("SourceHanSansSC-Regular.otf")]
    public void OriginalOffsetsMatchStandaloneGlyphPixelsAndMetrics(string file)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file);
        if (!File.Exists(path)) Assert.Skip("Requires the installed font " + file);
        var catalog = new SystemFontCatalog(); catalog.AddFile(path); var pool = new FontStorage();
        Assert.NotEmpty(catalog.Faces);
        foreach (var face in catalog.Faces)
        {
            if (file == "arialbi.ttf") Assert.True(face.Face.Bold && face.Face.Italic);
            byte[] standalone = face.Load();
            foreach (bool em in new[] { true, false })
            {
                var settings = new StbTrueTypeSharpSettings { UseEmToPixelsScale = em };
                using var before = new StbTrueTypeSharpLoader(settings).Load(standalone);
                using var after = new StbFontSource(pool, face, settings);
                const float size = 33.5f;
                before.GetMetricsForSize(size, out int a, out int d, out int h); after.GetMetricsForSize(size, out int aa, out int dd, out int hh);
                Assert.Equal((a, d, h), (aa, dd, hh)); Assert.Equal(before.CalculateScaleForTextShaper(size), after.CalculateScaleForTextShaper(size));
                foreach (int cp in new int[] { 'A', 'g', 'Å', 'に', '汉', '體', 0x20000, 0x10ffff })
                {
                    var glyph = before.GetGlyphId(cp); Assert.Equal(glyph, after.GetGlyphId(cp));
                    if (glyph is not int id) continue;
                    var box = Box(before, id); Assert.Equal(box, Box(after, id));
                    int w = box.Right - box.Left, height = box.Bottom - box.Top;
                    if (w <= 0 || height <= 0) continue;
                    int stride = w + 3; byte[] expected = new byte[1 + stride * height], actual = new byte[expected.Length];
                    before.RasterizeGlyphBitmap(id, size, expected, 1, w, height, stride); after.RasterizeGlyphBitmap(id, size, actual, 1, w, height, stride);
                    Assert.True(expected.AsSpan().SequenceEqual(actual), $"Bitmap mismatch: {file}#{face.Face.Index} U+{cp:X}, em={em}");
                }
                static (int Advance, int Left, int Top, int Right, int Bottom) Box(IFontSource source, int id)
                { source.GetGlyphMetrics(id, size, out int advance, out int left, out int top, out int right, out int bottom); return (advance, left, top, right, bottom); }
            }
        }
    }

    [Fact]
    public void APrivateFileRemainsStableUntilReloadEvenAfterRenameAndSiblingEviction()
    {
        var (regular, styled) = LatinFonts();
        string dir = TestArtifacts.DirectoryFor("font-versions/" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "private.ttf"), retired = Path.Combine(dir, "v1.ttf");
        File.Copy(regular, path); var catalog = new SystemFontCatalog(); catalog.AddFile(path);
        string family = Assert.Single(catalog.Faces).Face.Names[0];
        using var fonts = new FontProvider(catalog, [family]);
        var style = new TextStyle { FontFamily = family, Size = 27 };
        var original = fonts.Measure("MW.g", style, 1);
        if (OperatingSystem.IsWindows()) Assert.Throws<IOException>(() => File.OpenWrite(path).Dispose());
        File.Move(path, retired); File.Copy(styled, path); // Existing readers retain v1, later source creations must share it.
        for (int i = 0; i < 19; i++)
        { fonts.BeginFrame(); fonts.Measure("MN", style with { FontFamily = $"missing-{i}" }, 1); fonts.TrimUnused(); }
        Assert.Equal(16, fonts.Statistics.Entries); Assert.True(fonts.Statistics.Evictions > 0);
        Assert.Equal(original, fonts.Measure("MW.g", style, 1));
        var old = fonts.StorageStatistics; Assert.Equal((1, new FileInfo(retired).Length, 0L), (old.MappedFiles, old.MappedBytes, old.ManagedBytes));
        if (OperatingSystem.IsWindows()) Assert.InRange(old.ResidentMappedBytes!.Value, 1, old.MappedBytes + Environment.SystemPageSize - 1);

        fonts.SetFallbacks([family], reloadFiles: true); Assert.True(Assert.Single(catalog.Faces).Face.Bold); Assert.Equal(0, fonts.StorageStatistics.MappedFiles);
        using (File.Open(retired, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } // last lease closed promptly
        var changed = fonts.Measure("MW.g", style with { Bold = true, Italic = true }, 1); Assert.NotEqual(original, changed);
        Assert.Equal(new FileInfo(styled).Length, fonts.StorageStatistics.MappedBytes);
        fonts.Dispose(); Assert.Equal(0, fonts.Statistics.FontStorage!.MappedBytes);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Assert.Throws<ObjectDisposedException>(() => fonts.GetFont(style, 1));
    }

    [Fact]
    public void MemoryFontIsOneImmutableBufferForBothScaleModesAndRemainsOwnedByTheCatalog()
    {
        var (path, _) = LatinFonts(); byte[] input = File.ReadAllBytes(path);
        var catalog = new SystemFontCatalog(); catalog.AddMemory(input); Array.Clear(input);
        var face = Assert.Single(catalog.Faces); Assert.Empty(face.Path);
        var style = new TextStyle { FontFamily = face.Face.Names[0], Size = 27 };
        using var fonts = new FontProvider(catalog);
        Assert.True(fonts.Measure("AZ", style, 1).Advance > 0);
        // Force the private/non-Windows design-table path, even if the bytes came from a Windows font.
        var unavailable = new SystemFontFace(face.Asset, face.Face with { Names = ["No such face 107"], FamilyNames = [] });
        var pool = new FontStorage(); using var lease = pool.Open(face);
        Assert.Equal(lease.Face.DesignCell(27), ScriptFontCell.Resolve(pool, unavailable, 27, false, false));
        Assert.True(fonts.Measure("AZ", style with { ScriptFont = style.FontFamily, FixedPitch = false }, 2).Advance > 0);
        Assert.Equal((2, input.LongLength, 0L), (fonts.Statistics.Entries, fonts.Statistics.Bytes, fonts.StorageStatistics.MappedBytes));
        fonts.SetFallbacks([style.FontFamily]); Assert.Equal(0, fonts.Statistics.Entries);
        Assert.Equal(input.LongLength, fonts.StorageStatistics.ManagedBytes); Assert.True(fonts.Measure("Å", style, 1).Advance > 0);
    }

    [Fact]
    public void StaleMetadataCannotBypassBoundsCheckingOrLeakAPartiallyBuiltSystem()
    {
        var (regular, styled) = LatinFonts(); string dir = TestArtifacts.DirectoryFor("font-bounds/" + Guid.NewGuid().ToString("N"));
        string bad = Path.Combine(dir, "old.ttf"); File.Copy(styled, bad);
        var catalog = new SystemFontCatalog(); catalog.AddFile(regular); catalog.AddFile(bad);
        var first = catalog.Faces.Single(f => !f.Face.Bold); var second = catalog.Faces.Single(f => f.Face.Bold);
        string fallback = second.Face.Names.First(n => catalog.Find(n) == second);
        using var fonts = new FontProvider(catalog, [fallback]); var style = new TextStyle { FontFamily = first.Face.Names[0] };
        byte[] data = File.ReadAllBytes(bad); int n = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
        int head = Enumerable.Range(0, n).Select(i => 12 + 16 * i).Single(p => data.AsSpan(p, 4).SequenceEqual("head"u8));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(head + 12), 12); File.WriteAllBytes(bad, data);
        Assert.Throws<InvalidDataException>(() => fonts.GetFont(style, 1)); Assert.Equal(0, fonts.StorageStatistics.MappedFiles);
        File.WriteAllBytes(bad, data[..32]); Assert.Throws<InvalidDataException>(() => fonts.GetFont(style, 1));
        Assert.Equal(0, fonts.StorageStatistics.MappedFiles);
    }

    private static (string Regular, string Styled) LatinFonts()
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var (regular, styled) in new[] { (Path.Combine(dir, "arial.ttf"), Path.Combine(dir, "arialbi.ttf")),
            ("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-BoldOblique.ttf") })
            if (File.Exists(regular) && File.Exists(styled)) return (regular, styled);
        Assert.Skip("Requires Arial or DejaVu Sans regular and bold italic."); return default;
    }
}
