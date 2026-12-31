using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveMaker.Cli;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Tests.Localization;

public sealed class VariableNameCatalogTests
{
    [Fact]
    public void CliExportsScopedDeclarationsAndStaticTableSchemasWithoutRenamingIdentifiers()
    {
        using var tmp = new LocalizationTemporaryDirectory();
        string game = Path.Combine(tmp.Path, "game"), lang = Path.Combine(tmp.Path, "zh"), output = Path.Combine(tmp.Path, "out");
        Directory.CreateDirectory(game);
        var empty = LocalizationFixtures.S("");
        var project = new LpbProject { Version = 105, Width = 640, Height = 480, SecondaryWidth = 640, SecondaryHeight = 480,
            ProjectName = empty, InitialScript = LocalizationFixtures.S("a.lsb"), ProjectDirectory = empty, InsertDiskPrompt = empty, ExitPrompt = empty };
        project.SystemSettings.Add(new(LocalizationFixtures.S("Score"), new Operand.Integer(5)));
        File.WriteAllBytes(Path.Combine(game, "live.lpb"), project.Write());
        File.WriteAllText(Path.Combine(game, "items.tsv"), "Name char 10\t個数 int\t\r\nApple\t2\t\r\n", new UTF8Encoding(true));
        var a = Script(); Declare(a, "score", 0); Declare(a, "_tmp", 2); Declare(a, "@Title", 0); Declare(a, "____0", 2);
        Declare(a, "__author", 1); Declare(a, "状態", 3);
        void Calc(string text) => a.Commands.Add(new() { Type = CommandType.Calc, LineNumber = (uint)(a.Commands.Count + 100), Arguments = { ["Calc"] = ExpressionParser.Parse(text) } });
        Calc("DBCreateTable(\"B\",TRUE)"); Calc("DBLoadTsvFile(\"items.tsv\")");
        Calc("DBCreateTable(\"A\",FALSE)"); Calc("DBAddField(\"Name\",PT_STR,12)");
        Calc("DBSetActive(\"b\")"); Calc("DBAddField(\"level\",PT_INT,0)");
        Calc("DBSetActive(dynamic)"); Calc("DBAddField(\"no known table\",PT_INT,0)");
        Calc("DBCreateTable(dynamic,TRUE)"); Calc("DBAddField(\"still unknown\",PT_STR,0)");
        var b = Script(); Declare(b, "SCORE", 2);
        File.WriteAllBytes(Path.Combine(game, "a.lsb"), a.Write(LsbFileFormat.Utf8)); File.WriteAllBytes(Path.Combine(game, "b.lsb"), b.Write(LsbFileFormat.Utf8));
        Run("export-vntt", game, lang);
        var package = TranslationPackage.Load(lang); Assert.Empty(package.LoadReport.Diagnostics);
        var catalog = Assert.IsType<VariableNameCatalog>(package.Variables);
        Assert.False(catalog.HasRootTranslations);
        Assert.Equal(["Score", "__author", "_tmp", "状態", "A", "B", "Name", "Name", "level", "個数"], catalog.Entries.Select(e => e.Message));
        var anchors = catalog.Metadata.Entries;
        Assert.Equal([VariableNameKind.Variable, VariableNameKind.Variable, VariableNameKind.Variable, VariableNameKind.Variable,
            VariableNameKind.Table, VariableNameKind.Table, VariableNameKind.Field, VariableNameKind.Field, VariableNameKind.Field, VariableNameKind.Field], anchors.Select(a => a.Kind));
        Assert.Equal(anchors.Select(e => e.Original), catalog.Entries.Select(e => e.Message));
        Assert.All(anchors, e => Assert.Equal("sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(e.Original))), e.OriginalHash));
        Assert.Equal([new("live.lpb", null, null, "status", "Integer"), new("a.lsb", 0, 100, "global", "Integer"), new("b.lsb", 0, 100, "local", "Integer")], anchors[0].Declarations);
        Assert.Equal(["A", "B"], anchors.Where(e => e.Original == "Name").Select(e => e.Table));
        Assert.Equal("B", anchors.Single(e => e.Original == "level").Table);
        Assert.Equal(new("items.tsv", null, 1, "table", "Integer"), Assert.Single(anchors[^1].Declarations));
        Assert.Equal("status", anchors[5].Declarations.Single().Scope); Assert.Equal("auto", anchors[1].Declarations.Single().Scope);
        using var report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(lang, "meta", "export-report.json")));
        var counts = report.RootElement.GetProperty("variableNameKinds"); Assert.Equal((4, 2, 4), (counts.GetProperty("variable").GetInt32(), counts.GetProperty("table").GetInt32(), counts.GetProperty("field").GetInt32()));
        Assert.Equal(1, report.RootElement.GetProperty("skippedTemporaryDeclarations").GetInt32());
        catalog.Entries[0] = new() { Message = "分数" }; catalog.Entries[6] = new() { Message = "名称" }; catalog.Entries[7] = new() { Message = "商品名" };
        var data = Path.Combine(lang, "translate", "variables.json"); var meta = Path.Combine(lang, "meta", "variables.vntt.meta.json");
        LocalizationJson.Write(data, catalog.Entries, LocalizationJson.Context.ListVnttEntry);
        Run("import-vntt", game, lang, "--output", output);
        Assert.Equal(File.ReadAllBytes(data), File.ReadAllBytes(Path.Combine(output, "translate", "variables.json")));
        Assert.Equal(File.ReadAllBytes(meta), File.ReadAllBytes(Path.Combine(output, "meta", "variables.vntt.meta.json")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(game, "a.lsb")), File.ReadAllBytes(Path.Combine(output, "files", "a.lsb")));
        catalog = TranslationPackage.Load(output).Variables!;
        Assert.Equal("分数", catalog.Find(VariableNameKind.Variable, null, "sCoRe")); Assert.Null(catalog.Find(VariableNameKind.Table, null, "SCORE"));
        Assert.Equal("名称", catalog.Find(VariableNameKind.Field, "a", "NAME")); Assert.Equal("商品名", catalog.Find(VariableNameKind.Field, "b", "name"));
        Run("export-vntt", game, lang, "--no-variables", "--overwrite");
        Assert.False(File.Exists(data)); Assert.False(File.Exists(meta)); Assert.NotNull(TranslationPackage.Load(lang).Literals);
        Run("export-vntt", game, lang, "--no-literals", "--overwrite");
        Assert.True(File.Exists(data)); Assert.True(File.Exists(meta)); Assert.Null(TranslationPackage.Load(lang).Literals);
    }

    [Fact]
    public void OnlyTheCompleteMenuExpansionIsSuppressedNotSimilarlyNamedLocals()
    {
        using var tmp = new LocalizationTemporaryDirectory(); var s = Script();
        string[] group = ["_tmp", "_tmpno", "_tmpid"];
        foreach (var page in new[] { @"ノベルシステム\選択メニュー\■選択実行.lsb", "custom.lsb" })
        {
            foreach (var name in group)
            {
                Declare(s, name, 2);
                if (name != "_tmpno") s.Commands[^1].Arguments["Type"] = (byte)OperandType.String;
            }
            s.Commands.Add(new() { Type = CommandType.Call, Arguments = { ["Page"] = new LabelReference(LocalizationFixtures.S(page), 0) } });
            foreach (var name in group) s.Commands.Add(new() { Type = CommandType.VarDel, Arguments = { ["Name"] = LocalizationFixtures.S(name) } });
        }
        var report = new LocalizationReport(); var scanner = new VariableNameScanner(new DirectorySurveyFileSource(tmp.Path), LocalizationFixtures.Encoding, report);
        scanner.AddScript(s, "menus.lsb"); var catalog = scanner.Build();
        Assert.Equal(3, report.SkippedTemporaryDeclarations); Assert.Equal(3, catalog.Entries.Count);
        Assert.All(catalog.Metadata.Entries, a => Assert.InRange(Assert.Single(a.Declarations).CommandIndex!.Value, 7, 9));
    }

    [Fact]
    public void BadRowsAreIsolatedButMisalignmentOrMissingMetadataDisablesTheNameCatalog()
    {
        using var tmp = new LocalizationTemporaryDirectory(); var dir = tmp.Path;
        LocalizationJson.Write(Path.Combine(dir, "manifest.json"), new() { Language = "zh", DisplayName = "Chinese" }, LocalizationJson.Context.TranslationManifest);
        var anchors = new VariableNameMetadata { Entries = [] };
        string[] names = ["untouched", "empty", "hash", "tab", "cr", "lf", "good"];
        foreach (var n in names) anchors.Entries.Add(new(VariableNameKind.Variable, null, n, TranslationHash.Text(n), [new("main.lsb", 5, 10, "global", "String")]));
        anchors.Entries[2] = anchors.Entries[2] with { OriginalHash = "stale" };
        string data = Path.Combine(dir, "translate/variables.json"), meta = Path.Combine(dir, "meta/variables.vntt.meta.json");
        LocalizationJson.Write(meta, anchors, LocalizationJson.Context.VariableNameMetadata);
        var pkg = TranslationPackage.Load(dir); Assert.Null(pkg.Variables); Assert.Empty(pkg.LoadReport.Diagnostics);
        LocalizationJson.Write(data, [new() { Message = "one" }], LocalizationJson.Context.ListVnttEntry);
        pkg = TranslationPackage.Load(dir); Assert.Null(pkg.Variables); Assert.Equal("catalog-load", Assert.Single(pkg.LoadReport.Diagnostics).Code);
        string[] values = ["untouched", "", "不匹配", "a\tb", "a\rb", "a\nb", "有效"];
        LocalizationJson.Write(data, values.Select(s => new VnttEntry { Message = s }).ToList(), LocalizationJson.Context.ListVnttEntry);
        pkg = TranslationPackage.Load(dir); Assert.Equal(4, pkg.LoadReport.Rejected);
        Assert.Equal(new int?[] { 2, 3, 4, 5 }, pkg.LoadReport.Diagnostics.Select(d => d.Entry));
        Assert.All(names[..^1], n => Assert.Null(pkg.Variables!.Find(VariableNameKind.Variable, null, n)));
        Assert.Equal("有效", pkg.Variables!.Find(VariableNameKind.Variable, null, "GOOD")); Assert.True(pkg.Variables.HasRootTranslations);
        File.Delete(meta); pkg = TranslationPackage.Load(dir); Assert.Null(pkg.Variables); Assert.Equal("catalog-load", Assert.Single(pkg.LoadReport.Diagnostics).Code);
    }

    internal static LsbScript Script() { var script = new LsbScript { ParameterStreamSize = 1 }; for (int i = 0; i < 64; i++) script.CommandParameterMasks.Add([0]); return script; }
    internal static void Declare(LsbScript script, string name, byte scope) => script.Commands.Add(new() { Type = CommandType.VarNew, LineNumber = (uint)(script.Commands.Count + 100),
        Arguments = { ["Name"] = LocalizationFixtures.S(name), ["Type"] = (byte)OperandType.Integer, ["InitVal"] = new LiveParser(), ["Scope"] = scope } });
    private static void Run(params string[] args) { using var messages = new StringWriter(); Assert.True(CliApplication.Run(args, messages, messages) == 0, messages.ToString()); }
}
