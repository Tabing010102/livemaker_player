using System.Text;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Localization;

public sealed class CinemaTranslationTests
{
    [Fact]
    public void ExportsEachTextTrackAndReplacesOnlyValidatedText()
    {
        var bytes = Cinema("\r\nline");
        var movie = LcmReader.Read(bytes, Encoding.UTF8);
        var catalog = CinemaLocalization.Export(movie, "movie.lcm");
        Assert.Equal(new[] { "字幕0\r\nline", "字幕1" }, catalog.Entries.Select(e => e.Message));
        VnttCompatibilityTests.AssertCompatible(catalog.Entries);
        Assert.Equal(0, CinemaLocalization.Apply(movie, "movie.lcm", catalog).Changed);
        var original = Assert.IsType<CinemaText>(movie.Tracks[0].Content);
        catalog.Entries[0] = catalog.Entries[0] with { Message = "中文\n𠀀" };
        catalog.Metadata.Entries[1] = catalog.Metadata.Entries[1] with { OriginalHash = "bad" };
        var report = CinemaLocalization.Apply(movie, "movie.lcm", catalog);
        Assert.Equal((1, 1, 1), (report.Accepted, report.Changed, report.Rejected));
        Assert.Equal(original with { Text = "中文\r\n𠀀" }, movie.Tracks[0].Content);
        Assert.Equal("字幕1", Assert.IsType<CinemaText>(movie.Tracks[1].Content).Text);
        Assert.Equal(bytes, movie.OriginalBytes.ToArray());
    }

    [Fact]
    public void RealSampleAndOfficialCinemaHaveNoTextTracks()
    {
        var sample = Directory.GetFiles(TestResources.SampleExtractDirectory, "*.lcm", SearchOption.AllDirectories);
        var official = Directory.GetFiles(TestResources.OfficialDirectory, "*.lcm", SearchOption.AllDirectories);
        Assert.Equal(12, sample.Length);
        Assert.Equal(15, official.Length);
        foreach (var file in sample.Concat(official))
            Assert.Empty(CinemaLocalization.Export(LcmReader.Read(File.ReadAllBytes(file)), Path.GetFileName(file)).Entries);
    }

    [Fact]
    public void WorkspaceListsTextResourcesAndKeepsCinemaCatalogForRuntime()
    {
        using var temp = new LocalizationTemporaryDirectory();
        var sourcePath = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(sourcePath);
        File.WriteAllBytes(Path.Combine(sourcePath, "movie.lcm"), Cinema());
        File.WriteAllText(Path.Combine(sourcePath, "text.tsv"), "key\tvalue", Encoding.UTF8);
        File.WriteAllText(Path.Combine(sourcePath, "menu.lpm"), "<?xml version=\"1.0\" encoding=\"UTF-8\"?><PrevMenu><Version>200</Version><Button><Item><Name>id</Name><Path>image.gal</Path></Item></Button></PrevMenu>", Encoding.UTF8);
        var output = Path.Combine(temp.Path, "translations", "zh");
        var source = new DirectorySurveyFileSource(sourcePath);
        var result = LocalizationWorkspace.Export(source, Encoding.UTF8, output, new TranslationManifest { Language = "zh", DisplayName = "中文" });
        Assert.Equal(2, result.CinemaSegments);
        Assert.Equal(2, result.Resources.Count);
        Assert.Contains(result.Resources, r => r.Kind == "lpm-xml" && r.Fields!.Contains("Name", StringComparer.Ordinal));
        var catalog = TranslationPackage.Load(output).Catalogs["movie.lcm"];
        catalog.Entries[0] = catalog.Entries[0] with { Message = "译文" };
        TranslationPackage.WriteCatalog(output, catalog);
        var import = LocalizationWorkspace.Import(source, Encoding.UTF8, output);
        Assert.Equal(0, import.Rejected);
        Assert.Contains(import.Diagnostics, d => d.Code == "cinema-runtime");
        var cinema = LcmReader.Read(Cinema(), Encoding.UTF8);
        Assert.Equal(1, TranslationPackage.Load(output).Apply(cinema, "movie.lcm").Changed);
    }

    internal static byte[] Cinema(string firstSuffix = "", Encoding? encoding = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        void Text(string text) { var bytes = (encoding ?? Encoding.UTF8).GetBytes(text); writer.Write(bytes.Length); writer.Write(bytes); }
        writer.Write("LiveCinema112"u8);
        writer.Write(640); writer.Write(480); writer.Write(0); writer.Write((byte)0);
        writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(2);
        for (var i = 0; i < 2; i++)
        {
            writer.Write((byte)1); writer.Write(i - 1); writer.Write(10); writer.Write(i);
            writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(new byte[3]);
            for (var j = 0; j < 6; j++) writer.Write(0);
            writer.Write(new byte[2]); writer.Write(0.0); writer.Write(0.0);
            writer.Write(1.0); writer.Write(1.0); writer.Write((byte)0);
            writer.Write(255); writer.Write(255); writer.Write((byte)0);
            for (var j = 0; j < 8; j++) writer.Write(0);
            writer.Write(new byte[2]); writer.Write(1.0); writer.Write(1.0); writer.Write((byte)0);
            for (var j = 0; j < 4; j++) writer.Write(0);
            Text(FormattableString.Invariant($"字幕{i}") + (i == 0 ? firstSuffix : "")); writer.Write((byte)0); Text("font");
            writer.Write(24); writer.Write(0); writer.Write((byte)0); writer.Write(0xffffff); writer.Write((byte)1);
        }
        return stream.ToArray();
    }
}
