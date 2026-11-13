using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.Vm;

namespace LiveMaker.Tests.Localization;

public sealed class RuntimeNameTableTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RuntimePackageInjectsNamesBeforeDbLoadAndRespectsExplicitFileOverride(bool explicitFile)
    {
        var game = SaveIntegrationTests.Scratch(); var language = Path.Combine(game, "translations", "zh-Hans");
        var original = LocalizationFixtures.Script().Write(); File.WriteAllBytes(Path.Combine(game, "script.lsb"), original);
        var namePath = GamePath.GetContainedPath(game, NameTable.DefaultPath); Directory.CreateDirectory(Path.GetDirectoryName(namePath)!);
        var names = LocalizationFixtures.Encoding.GetBytes(LocalizationFixtures.Names().Translate(new Dictionary<string, string>()));
        File.WriteAllBytes(namePath, names);
        LocalizationWorkspace.Export(new DirectorySurveyFileSource(game), LocalizationFixtures.Encoding, language,
            new TranslationManifest { Language = "zh-Hans", DisplayName = "简体中文" });
        var catalog = TranslationPackage.Load(language).Catalogs["script.lsb"];
        catalog.Entries[0] = catalog.Entries[0] with { Name = "译名😀" }; TranslationPackage.WriteCatalog(language, catalog);
        if (explicitFile)
        {
            var overlay = GamePath.GetContainedPath(Path.Combine(language, "files"), NameTable.DefaultPath);
            Directory.CreateDirectory(Path.GetDirectoryName(overlay)!);
            File.WriteAllText(overlay, "画像\t文字列\r\ndir\\hero.gal\t手工\\n", new System.Text.UTF8Encoding(true));
        }
        using var files = GameFileSystem.Open(game, language: "zh-Hans"); var encoding = new LmEncoding();
        var scripts = new VfsScriptSource(files, encoding);
        var report = RuntimeTranslation.Install(TranslationPackage.Load(language), files, scripts, encoding);
        Assert.Equal(0, report.Rejected);
        var vm = new LmVm(scripts) { Files = files };
        vm.Expressions.Database.Create("names", false);
        Assert.True(vm.Expressions.Evaluator.Evaluate("DBLoadTsvFile(\"グラフィック\\名前\\名前.txt\")").AsBool());
        Assert.Equal((explicitFile ? "手工" : "译名😀") + "\r\n", vm.Expressions.Database.Active!.Records[0][1].AsString());
        Assert.Equal(names, File.ReadAllBytes(namePath)); Assert.Equal(original, File.ReadAllBytes(Path.Combine(game, "script.lsb")));
        if (!explicitFile) Assert.False(Directory.Exists(Path.Combine(language, "files")));
    }
}
