using System.Text;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;

namespace LiveMaker.Tests.Localization;

public sealed class TranslationPackageTests
{
    [Fact]
    public void RuntimeCatalogRetainsSameNameScriptsInDifferentDirectoriesAndSkipsBadAnchors()
    {
        using var directory = new LocalizationTemporaryDirectory();
        var left = LocalizationFixtures.Script();
        var right = LocalizationFixtures.Script();
        var a = ScriptLocalization.Export(left, "left/a.lsb", LocalizationFixtures.Names());
        var b = ScriptLocalization.Export(right, "right/a.lsb", LocalizationFixtures.Names());
        TranslationPackage.WriteCatalog(directory.Path, a);
        TranslationPackage.WriteCatalog(directory.Path, b);
        LocalizationJson.Write(Path.Combine(directory.Path, "manifest.json"), new TranslationManifest
        { Language = "zh-Hans", DisplayName = "简体中文", Fonts = ["Noto Sans CJK SC"] }, LocalizationJson.Context.TranslationManifest);
        var package = TranslationPackage.Load(directory.Path);
        Assert.Equal(2, package.Catalogs.Count);
        Assert.Empty(package.LoadReport.Diagnostics);
        Assert.Equal(0, package.Apply(left, @"LEFT\a.lsc:label").Changed);
        Assert.Equal(right.Write(), left.Write());
        a.Entries[0] = a.Entries[0] with { Message = a.Entries[0].Message.Replace("AB", "译文", StringComparison.Ordinal) };
        a.Metadata.Entries[1] = a.Metadata.Entries[1] with { OriginalHash = "invalid" };
        TranslationPackage.WriteCatalog(directory.Path, a);
        package = TranslationPackage.Load(directory.Path);
        var report = package.Apply(left, "left/a.lsb");
        Assert.Equal((1, 1, 1), (report.Accepted, report.Changed, report.Rejected));
        Assert.Single(report.Diagnostics);
        Assert.Equal(0, package.Apply(right, "right/a.lsb").Changed);
        Assert.Equal("译", Assert.IsType<CharacterGlyph>(left.Commands[0].Text!.Glyphs[2]).Character.Text);
        Assert.Equal("O", Assert.IsType<CharacterGlyph>(left.Commands[0].Text!.Glyphs[14]).Character.Text);
    }

    [Fact]
    public void ImportWritesUnicodeScriptsAndBomNameTableToTheVfsOverlay()
    {
        using var directory = new LocalizationTemporaryDirectory();
        var game = Path.Combine(directory.Path, "game");
        Directory.CreateDirectory(game);
        var scriptPath = Path.Combine(game, "script.lsb");
        var original = LocalizationFixtures.Script().Write();
        File.WriteAllBytes(scriptPath, original);
        var namePath = GamePath.GetContainedPath(game, NameTable.DefaultPath);
        Directory.CreateDirectory(Path.GetDirectoryName(namePath)!);
        File.WriteAllBytes(namePath, LocalizationFixtures.Encoding.GetBytes(LocalizationFixtures.Names().Translate(new Dictionary<string, string>())));
        var source = new DirectorySurveyFileSource(game);
        var language = Path.Combine(game, "translations", "zh-Hans");
        var export = LocalizationWorkspace.Export(source, LocalizationFixtures.Encoding, language,
            new TranslationManifest { Language = "zh-Hans", DisplayName = "简体中文" });
        Assert.Equal(2, export.TextPages);
        foreach (string path in new[] { "manifest.json", "meta/scripts/script.lsb.vntt.meta.json", "meta/literals.vntt.meta.json", "meta/variables.vntt.meta.json" })
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(language, path)));
            Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        }
        var package = TranslationPackage.Load(language);
        var catalog = package.Catalogs["script.lsb"];
        catalog.Entries[0] = catalog.Entries[0] with { Name = "主角", Message = catalog.Entries[0].Message.Replace("AB", "汉𠀀", StringComparison.Ordinal) };
        TranslationPackage.WriteCatalog(language, catalog);
        var result = LocalizationWorkspace.Import(source, LocalizationFixtures.Encoding, language);
        Assert.Equal((2, 1, 0), (result.Accepted, result.Changed, result.Rejected));
        Assert.Equal(original, File.ReadAllBytes(scriptPath));
        using var vfs = GameFileSystem.Open(game, language: "zh-Hans");
        var translated = vfs.ReadAllBytes("script.lsb");
        Assert.Equal("LMU8"u8.ToArray(), translated[..4]);
        Assert.Equal(LsbFileFormat.Utf8, LsbScript.Read(translated, LocalizationFixtures.Encoding).Format);
        var nameBytes = vfs.ReadAllBytes(NameTable.DefaultPath);
        Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, nameBytes[..3]);
        Assert.Contains("主角\\n\tkeep", new LmEncoding().DecodeText(nameBytes), StringComparison.Ordinal);
        Assert.Contains("未使用\\n\tmore", new LmEncoding().DecodeText(nameBytes), StringComparison.Ordinal);
        var runtimeNames = TranslationPackage.Load(language).CreateNameTableOverride(source, LocalizationFixtures.Encoding);
        Assert.Equal(nameBytes, runtimeNames);
        Assert.Throws<IOException>(() => LocalizationWorkspace.Import(source, LocalizationFixtures.Encoding, language));
    }

    [Fact]
    public void BrokenCatalogDoesNotBlockOtherScriptsAndManifestVersionsAreChecked()
    {
        using var directory = new LocalizationTemporaryDirectory();
        var catalog = ScriptLocalization.Export(LocalizationFixtures.Script(), "good.lsb");
        TranslationPackage.WriteCatalog(directory.Path, catalog);
        File.WriteAllText(Path.Combine(directory.Path, "meta", "scripts", "bad.vntt.meta.json"), "invalid", Encoding.UTF8);
        var manifestPath = Path.Combine(directory.Path, "manifest.json");
        LocalizationJson.Write(manifestPath, new TranslationManifest { Language = "en", DisplayName = "English" }, LocalizationJson.Context.TranslationManifest);
        var package = TranslationPackage.Load(directory.Path);
        Assert.Single(package.Catalogs);
        Assert.Equal("catalog-load", Assert.Single(package.LoadReport.Diagnostics).Code);
        LocalizationJson.Write(manifestPath, new TranslationManifest { Version = 2, Language = "en", DisplayName = "English" }, LocalizationJson.Context.TranslationManifest);
        Assert.Throws<InvalidDataException>(() => TranslationPackage.Load(directory.Path));
        File.WriteAllText(manifestPath, """{"language":"en","displayName":"English"}""");
        Assert.Throws<JsonException>(() => TranslationPackage.Load(directory.Path));
        File.WriteAllText(manifestPath, """{"version":1,"language":"en","displayName":"English","unknown":1}""");
        Assert.Throws<JsonException>(() => TranslationPackage.Load(directory.Path));
    }
}
