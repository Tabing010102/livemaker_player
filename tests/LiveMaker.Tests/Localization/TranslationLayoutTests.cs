using LiveMaker.Cli;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Tests.Localization;

public sealed class TranslationLayoutTests
{
    [Theory]
    [InlineData("split")]
    [InlineData("flat")]
    [InlineData("messages")]
    [InlineData("wrapped-messages")]
    public void LayoutsBindTheSamePageNameCinemaAndLiteralInExportOrder(string shape)
    {
        using var tmp = new LocalizationTemporaryDirectory();
        string game = Path.Combine(tmp.Path, "game"), dir = Path.Combine(tmp.Path, "zh"), export = Path.Combine(tmp.Path, "export");
        Directory.CreateDirectory(Path.Combine(game, "chapter"));
        var script = LocalizationFixtures.Script();
        script.Commands.Add(new() { Type = CommandType.Calc, Arguments = { ["Calc"] = ExpressionParser.Parse("x = \"visible\"") } });
        VariableNameCatalogTests.Declare(script, "Score", 0);
        var bytes = script.Write(); File.WriteAllBytes(Path.Combine(game, "chapter/start.lsb"), bytes);
        var movie = CinemaTranslationTests.Cinema(encoding: LocalizationFixtures.Encoding); File.WriteAllBytes(Path.Combine(game, "start.lcm"), movie);
        var nameFile = Path.Combine(game, NameTable.DefaultPath); Directory.CreateDirectory(Path.GetDirectoryName(nameFile)!);
        File.WriteAllText(nameFile, "画像\t文字列\r\ndir\\hero.gal\t勇者\\n\r\n", System.Text.Encoding.UTF8);
        var source = new CountingSource(game);
        LocalizationWorkspace.Export(source, LocalizationFixtures.Encoding, export, new() { Language = "zh", DisplayName = "中文" });
        source.Reads.Clear();
        var disk = TranslationPackage.Load(export);
        var chapter = disk.Catalogs["chapter/start.lsb"]; chapter.Entries[0] = chapter.Entries[0] with { Name = "主角" };
        chapter.Entries[1] = new() { Message = @"甲\n乙" }; TranslationPackage.WriteCatalog(export, chapter);
        var cinema = disk.Catalogs["start.lcm"]; cinema.Entries[0] = new() { Message = @"甲\n乙" }; TranslationPackage.WriteCatalog(export, cinema);
        WriteRows(Path.Combine(export, "translate/literals.json"), @"path\name");
        WriteRows(Path.Combine(export, "translate/variables.json"), @"score\name");

        bool split = shape is "split" or "wrapped-messages", hasMeta = shape is "split" or "flat";
        foreach (string file in Directory.GetFiles(export, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(export, file).Replace('\\', '/');
            if (!hasMeta && !relative.StartsWith("translate/", StringComparison.Ordinal)) continue;
            string target = Path.Combine(dir, split ? relative : relative[(relative.IndexOf('/', StringComparison.Ordinal) + 1)..]);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target);
        }
        if (split) WriteRows(Path.Combine(dir, "literals.json"), "ignored flat catalog");
        var package = TranslationPackage.Load(dir, source, LocalizationFixtures.Encoding);
        Assert.Equal(hasMeta ? "中文" : "zh", package.Manifest.DisplayName);
        if (hasMeta) { Assert.Empty(package.LoadReport.Diagnostics); Assert.Empty(source.Reads); }
        else
        {
            Assert.Contains("Rebuilt 4", Assert.Single(package.LoadReport.Diagnostics).Message, StringComparison.Ordinal);
            Assert.Equal(1, source.Reads["chapter/start.lsb"]); Assert.Equal(1, source.Reads["start.lcm"]);
        }
        var actual = LsbScript.Read(bytes, LocalizationFixtures.Encoding, deferText: true);
        var names = new NameTranslationMap(); var report = package.Apply(actual, "chapter/start.lsb", names, resources: new([]));
        Assert.Equal(0, report.Accepted); // The literal role check must not wake the text instruction.
        Assert.Equal(@"path\name", actual.Commands[1].Get<LiveParser>("Calc").Operations.SelectMany(o => o.Operands).OfType<Operand.String>().Single().Value.Text);
        Assert.Equal("甲\n乙", ScriptLocalization.Export(actual, "chapter/start.lsb").Entries[1].Message);
        Assert.Equal("主角", names.Resolve(report)["勇者"]); Assert.Equal((2, 2, 0), (report.Accepted, report.Changed, report.Rejected));
        Assert.Equal(@"score\name", package.Variables!.Find(VariableNameKind.Variable, null, "Score"));
        var movieCopy = LcmReader.Read(movie, LocalizationFixtures.Encoding); Assert.Equal(0, package.Apply(movieCopy, "start.lcm").Rejected);
        Assert.Equal(@"甲\n乙", ((CinemaText)movieCopy.Tracks[0].Content).Text);
    }

    [Fact]
    public void AShortScriptOrBrokenSidecarCannotMisalignAnotherFile()
    {
        using var tmp = new LocalizationTemporaryDirectory();
        string game = Path.Combine(tmp.Path, "game"), lang = Path.Combine(tmp.Path, "out"); Directory.CreateDirectory(game);
        var bytes = RuntimeSessionTests.Fixture("first", "second").Write();
        foreach (string name in new[] { "ok", "short", "invalid" }) File.WriteAllBytes(Path.Combine(game, name + ".lsb"), bytes);
        WriteRows(Path.Combine(lang, "scripts/ok.lsb.json"), "甲", "乙");
        WriteRows(Path.Combine(lang, "scripts/short.lsb.json"), "孤立");
        WriteRows(Path.Combine(lang, "scripts/invalid.lsb.json"), "丙", "丁");
        File.WriteAllText(Path.Combine(lang, "scripts/invalid.lsb.vntt.meta.json"), "{}");
        var source = new CountingSource(game);
        var package = TranslationPackage.Load(lang, source, LocalizationFixtures.Encoding);
        Assert.Equal("ok.lsb", Assert.Single(package.Catalogs).Key); Assert.Equal(2, package.LoadReport.Rejected);
        Assert.Contains(package.LoadReport.Diagnostics, d => d.Message.Contains("short.lsb.json: The current game exports 2 entries, translation has 1", StringComparison.Ordinal));
        Assert.Contains(package.LoadReport.Diagnostics, d => d.Script == "scripts/invalid.lsb.json");
        Assert.DoesNotContain("invalid.lsb", source.Reads.Keys); // never replace an invalid, present sidecar
        Assert.False(File.Exists(Path.Combine(lang, "manifest.json"))); Assert.False(File.Exists(Path.Combine(lang, "scripts/ok.lsb.vntt.meta.json")));
    }

    private static void WriteRows(string path, params string[] values) =>
        LocalizationJson.Write(path, values.Select(v => new VnttEntry { Message = v }).ToList(), LocalizationJson.Context.ListVnttEntry);

    [Fact]
    public void TraceSelectsAManifestlessScriptsOnlyFolderDirectlyByName()
    {
        using var tmp = new LocalizationTemporaryDirectory();
        string game = Directory.CreateDirectory(Path.Combine(tmp.Path, "game")).FullName, folder = Path.Combine(tmp.Path, "software-output");
        File.WriteAllBytes(Path.Combine(game, "start.lsb"), RuntimeSessionTests.Fixture("first").Write());
        WriteRows(Path.Combine(folder, "scripts/start.lsb.json"), "已翻译");
        using var output = new StringWriter(); using var error = new StringWriter();
        int code = CliApplication.Run(["trace", game, "--script", "start.lsb", "--translations", folder, "--lang", "software-output", "--show-text",
            "--instant-text", "--time-ms", "5000", "--save-dir", Path.Combine(tmp.Path, "saves")], output, error);
        Assert.True(code == 0, error.ToString()); Assert.Contains("已翻译", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("catalog-rebuilt", Assert.Single(error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)), StringComparison.Ordinal);
    }

    [Fact]
    public void LiteralCheckingProtectsANewPageEventEvenWithAnOldSidecarWithoutExpandingTheWord()
    {
        using var tmp = new LocalizationTemporaryDirectory();
        string game = Directory.CreateDirectory(Path.Combine(tmp.Path, "game")).FullName, dir = Path.Combine(tmp.Path, "zh");
        var script = RuntimeSessionTests.Fixture("page");
        script.Commands.Add(new() { Type = CommandType.Calc, Arguments = { ["Calc"] = ExpressionParser.Parse("v = \"futureEvent\"") } });
        File.WriteAllBytes(Path.Combine(game, "start.lsb"), script.Write());
        LocalizationWorkspace.Export(new DirectorySurveyFileSource(game), LocalizationFixtures.Encoding, dir, new() { Language = "zh", DisplayName = "zh" });
        WriteRows(Path.Combine(dir, "translate/literals.json"), "译文");
        script.Commands[0].Text!.Glyphs.Add(new EventGlyph(LocalizationFixtures.S("\u0001futureEvent\r\narg")));
        var current = LsbScript.Read(script.Write(), LocalizationFixtures.Encoding, deferText: true);
        var deferred = Assert.IsAssignableFrom<Lazy<TpWord>>(current.Commands[0].Fields["Text"]);
        var result = TranslationPackage.Load(dir).Apply(current, "start.lsb", resources: new([]));
        Assert.Equal("EventName", Assert.Single(result.LiteralRejections).Reason); Assert.False(deferred.IsValueCreated); Assert.Equal(0, result.Accepted);
    }

    private sealed class CountingSource(string game) : ISurveyFileSource
    {
        private readonly DirectorySurveyFileSource source = new(game);
        internal Dictionary<string, int> Reads { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<SurveyFile> Files => source.Files;
        public SurveyArchiveInfo? ArchiveInfo => null;
        public Stream OpenRead(string name) { Reads[name] = Reads.GetValueOrDefault(name) + 1; return source.OpenRead(name); }
    }
}
