using System.Text.Json;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Localization;

public sealed class LiteralTranslationTests
{
    [Fact]
    public void MatchCurrentUsesAcrossScriptsWithoutTranslatingKeysOrCascadingReplacements()
    {
        using var dir = new LocalizationTemporaryDirectory();
        var game = Path.Combine(dir.Path, "game"); var lang = Path.Combine(dir.Path, "en");
        Directory.CreateDirectory(game);
        LsbScript Script(params string[] expressions)
        {
            var script = LocalizationFixtures.Script(); script.Commands.Clear();
            foreach (var expr in expressions)
            {
                var cmd = new LsbCommand { Type = CommandType.Calc, LineNumber = (uint)script.Commands.Count };
                cmd.Arguments.Add("Calc", ExpressionParser.Parse(expr)); script.Commands.Add(cmd);
            }
            return script;
        }
        var a = Script("AddArray(_tmp, \"Herb\")", "PushVar(\"Herb\", \"Fruit\")", "Exists(\"object\" ++ index)",
            "v = \"images/banner\"", "v = \"old/missing.gal\"", "SetProp(\"box\", PR_TEXT, \"covered\")");
        var b = Script("fruit == \"Herb\"", "v = \"Fruit\"", "VarExists(\"Herb\")", "Calc(\"script\")");
        Directory.CreateDirectory(Path.Combine(game, "images")); File.WriteAllBytes(Path.Combine(game, "images", "banner.png"), []);
        string table = Path.Combine(game, NameTable.DefaultPath); Directory.CreateDirectory(Path.GetDirectoryName(table)!);
        File.WriteAllText(table, "画像\t文字列\nherb.gal\tHerb\n", new System.Text.UTF8Encoding(true));
        File.WriteAllBytes(Path.Combine(game, "a.lsb"), a.Write(LsbFileFormat.Utf8)); File.WriteAllBytes(Path.Combine(game, "b.lsb"), b.Write(LsbFileFormat.Utf8));
        var source = new DirectorySurveyFileSource(game); var manifest = new TranslationManifest { Language = "en", DisplayName = "English" };
        LocalizationWorkspace.Export(source, LocalizationFixtures.Encoding, lang, manifest);
        var catalog = TranslationPackage.Load(lang).Literals!;
        Assert.Equal(new[] { "Fruit", "Herb" }, catalog.Entries.Select(e => e.Message));
        Assert.Equal(new[] { "menu", "compare" }, catalog.Metadata.Entries[1].Occurrences.Select(o => o.Role));
        var dataPath = Path.Combine(lang, "translate", "literals.json");
        string explicitTable = Path.Combine(lang, "files", NameTable.DefaultPath); Directory.CreateDirectory(Path.GetDirectoryName(explicitTable)!);
        File.WriteAllText(explicitTable, "画像\t文字列\nherb.gal\tMedicine\n", new System.Text.UTF8Encoding(true));
        LocalizationJson.Write(dataPath, [new() { Message = "" }, new() { Message = "Fruit\t" }], LocalizationJson.Context.ListVnttEntry);
        Directory.Delete(Path.Combine(lang, "translate", "scripts"), true); // a literal-only package still imports all scripts
        Directory.Delete(Path.Combine(lang, "meta", "scripts"), true);
        var report = LocalizationWorkspace.Import(source, LocalizationFixtures.Encoding, lang, Path.Combine(dir.Path, "offline"));
        Assert.Equal(0, report.Rejected);
        Assert.Equal(2, report.LiteralHits["Herb"]);
        Assert.Equal(3, report.LiteralRejections.Count); Assert.All(report.LiteralRejections, r => Assert.Equal("VariableName", r.Reason));
        Assert.Equal(2, report.Diagnostics.Count(d => d.Code == "literal-text"));
        Assert.Contains(report.Diagnostics, d => d.Code == "literal-name" && d.Message.Contains("Medicine", StringComparison.Ordinal));
        var shifted = Script("x = 0", "v = \"Herb\"", "Exists(\"Herb\" ++ suffix)", "v = \"Fruit\"");
        var package = TranslationPackage.Load(lang);
        package.Apply(shifted, "new-version.lsb", resources: new(source.Files.Select(f => f.Name)));
        var texts = shifted.Commands.SelectMany(c => c.Expressions()).SelectMany(e => e.Operations).SelectMany(o => o.Operands).OfType<Operand.String>();
        Assert.Equal(new[] { "Fruit\t", "Herb", "" }, texts.Select(t => t.Value.Text));
        var occurrence = catalog.Metadata.Entries[1].Occurrences[1];
        catalog.Metadata.Entries[1].Occurrences[1] = occurrence with { KeepOriginal = true };
        LocalizationJson.Write(Path.Combine(lang, "meta", "literals.vntt.meta.json"), catalog.Metadata, LocalizationJson.Context.LiteralMetadata);
        var scoped = TranslationPackage.Load(lang).Apply(b, "b.lsb", resources: new(source.Files.Select(f => f.Name)));
        Assert.Contains(scoped.LiteralRejections, r => r.Position == occurrence && r.Reason == "KeepOriginal");
        LocalizationWorkspace.Export(source, LocalizationFixtures.Encoding, lang, manifest, overwrite: true, includeLiterals: false);
        Assert.False(File.Exists(dataPath)); Assert.Null(TranslationPackage.Load(lang).Literals);
    }

    [Fact]
    public void RealPortEveryChangedOperandIsCoveredExceptVariableLookupKeys()
    {
        var tr = TestResources.RequireEnvironmentDirectory("LM_TR_TEST_DIR");
        using var source = GameSurveyFileSource.Open(TestResources.SampleGameDirectory, LocalizationFixtures.Encoding);
        using var dir = new LocalizationTemporaryDirectory();
        LocalizationWorkspace.Export(source, LocalizationFixtures.Encoding, dir.Path, new() { Language = "test", DisplayName = "test" });
        var package = TranslationPackage.Load(dir.Path);
        var positions = package.Literals!.Metadata.Entries.SelectMany(a => a.Occurrences.Select(p =>
            (p.Script, p.CommandIndex, p.LineNumber, p.Slot, p.OperationIndex, p.OperandIndex, a.Original))).ToHashSet();
        int hits = 0, properties = 0, keys = 0;
        foreach (string line in File.ReadLines(Path.Combine(tr, "reports", "lsb-literals.jsonl")))
        {
            using var json = JsonDocument.Parse(line); var r = json.RootElement;
            string Str(string k) => r.GetProperty(k).GetString()!; int N(string k) => r.GetProperty(k).GetInt32();
            string script = Str("script").Replace('\\', '/'); int cmd = N("cmd");
            bool found = positions.Contains((script, cmd, (uint)N("line"), Str("slot"), N("op"), N("arg"), Str("from")));
            if (r.GetProperty("key").GetBoolean()) { Assert.False(found); keys++; }
            else if (found) hits++;
            else
            {
                Assert.Equal("PR_TEXT", Str("slot"));
                Assert.Contains(package.Catalogs[script].Metadata.Entries, a => a.Kind == "property" && a.CommandIndex == cmd && a.LineNumber == N("line"));
                properties++;
            }
        }
        Assert.Equal((2492, 6, 40), (hits, properties, keys));
    }
}
