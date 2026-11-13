using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Text;
using LiveMaker.Tests.Archive;

namespace LiveMaker.Tests.Lsb;

public sealed class ArchiveSurveyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsAllStorageMethodsMeasuresZlibAndResolvesBomNameOverride(bool openDirectory)
    {
        using var directory = new ArchiveTemporaryDirectory();
        var archivePath = directory.File("Game.dat");
        var encoding = new LmEncoding();
        LsbString S(string value) => LsbString.FromText(value, encoding.GameEncoding);
        var text = new TpWord();
        text.Glyphs.AddRange([
            new EventGlyph(S("NAMELABEL\r\nhero")),
            new VariableGlyph(true) { Expression = S("DBDirectGetStr(\"names\",\"画像\",\"hero.gal\")") },
            new CharacterGlyph(S("A"))
        ]);
        var command = new LsbCommand { Type = CommandType.TextIns };
        command.Arguments.Add("Text", text);
        foreach (var name in new[] { "Target", "Hist", "Wait", "StopEvent" }) command.Arguments.Add(name, new LiveParser());
        var script = new LsbScript();
        script.Commands.Add(command);
        var scriptBytes = script.Write();
        var tableBytes = encoding.Encode("画像\t文字列\r\nhero.gal\tOriginal\\n\r\n");
        byte[] picture = "Gale106synthetic"u8.ToArray();
        byte[] other = [1, 2, 3, 4, 5];
        using (var writer = new VfWriter(archivePath, new VfWriterOptions { NameEncoding = encoding.GameEncoding }))
        {
            writer.Add("start.lsb", scriptBytes, VfCompressionMethod.Zlib);
            writer.Add("グラフィック\\名前\\名前.TXT", tableBytes, VfCompressionMethod.EncryptedZlib);
            writer.Add("グラフィック\\名前\\hero.gal", picture, VfCompressionMethod.None);
            writer.Add("other.bin", other, VfCompressionMethod.Encrypted);
            writer.Write();
        }
        var tablePath = directory.File(Path.Combine("グラフィック", "名前", "名前.txt"));
        Directory.CreateDirectory(Path.GetDirectoryName(tablePath)!);
        File.WriteAllText(tablePath, "画像\t文字列\r\nhero.gal\t译名\\n\r\n", new UTF8Encoding(true));

        using var source = GameSurveyFileSource.Open(openDirectory ? directory.Path : archivePath, encoding.GameEncoding);
        Assert.Equal(4, source.Files.Count);
        Assert.Equal(2, source.Files.Count(f => f.UncompressedSize is null));
        using (var resource = source.TryOpenResource(".\\グラフィック/名前/名前.TXT"))
        {
            Assert.NotNull(resource);
            Assert.Contains("译名", encoding.ReadText(resource), StringComparison.Ordinal);
        }
        using (var raw = source.OpenRead("グラフィック/名前/名前.txt"))
            Assert.Equal(tableBytes, ReadBytes(raw));
        var report = GameSurvey.Run(source, encoding.GameEncoding);
        Assert.NotNull(report.Archive);
        Assert.Equal(4, report.Archive.Entries);
        Assert.Equal(2, report.Archive.ScrambledEntries);
        Assert.Equal(scriptBytes.Length + tableBytes.Length + picture.Length + other.Length, report.UncompressedBytes);
        Assert.Equal(4, report.StorageMethods.Count);
        Assert.All(report.StorageMethods.Values, count => Assert.Equal(1, count));
        Assert.Equal(1, report.TextPageSegments);
        Assert.Equal(1, report.FoundNameKeys);
        Assert.Equal("译名", report.ResolvedNames["hero"]);
        Assert.Empty(report.ExpressionErrors);
    }

    [Fact]
    public void ExtractedDirectoryUsesTheSameCaseInsensitiveResourceLookup()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File("Mixed.TXT");
        File.WriteAllText(path, "plain", Encoding.UTF8);
        using var source = GameSurveyFileSource.Open(directory.Path, new LmEncoding().GameEncoding);
        Assert.Null(source.ArchiveInfo);
        Assert.Single(source.Files);
        using var stream = source.TryOpenResource(".\\mixed.txt");
        Assert.NotNull(stream);
        Assert.Equal("plain", new LmEncoding().ReadText(stream));
    }

    private static byte[] ReadBytes(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
