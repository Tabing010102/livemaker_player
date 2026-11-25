using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Tests.Localization;

public sealed class MessageOnlyCatalogTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void RebuildsInExportOrderAndRejectsOnlyTheMisalignedCatalog(bool dropLiteral, bool dropVariable)
    {
        using var dir = new LocalizationTemporaryDirectory();
        string game = Path.Combine(dir.Path, "source"), lang = Path.Combine(dir.Path, "zh");
        Directory.CreateDirectory(game);
        foreach (var (file, variable, message) in new[] { ("z", "Alpha", "Zulu"), ("a", "Zulu", "Alpha\r\nBravo") })
        {
            var s = VariableNameCatalogTests.Script(); VariableNameCatalogTests.Declare(s, variable, 0);
            s.Commands.Add(new() { Type = CommandType.Calc, Arguments = { ["Calc"] = LocalizationFixtures.Literal(new Operand.String(LocalizationFixtures.S(message))) } });
            File.WriteAllBytes(Path.Combine(game, file + ".lsb"), s.Write());
        }
        var source = new DirectorySurveyFileSource(game); var encoding = LocalizationFixtures.Encoding;
        LocalizationWorkspace.Export(source, encoding, lang, new() { Language = "zh", DisplayName = "zh" });
        void WriteMessages(string stem, params string[] values)
        {
            File.Delete(Path.Combine(lang, stem + ".vntt.meta.json"));
            LocalizationJson.Write(Path.Combine(lang, stem + ".json"), values.Select(v => new VnttEntry { Message = v }).ToList(), LocalizationJson.Context.ListVnttEntry);
        }
        WriteMessages("literals", dropLiteral ? ["only"] : ["甲\n乙", "末"]);
        WriteMessages("variables", dropVariable ? ["only"] : ["前", "后"]);
        var package = TranslationPackage.Load(lang, source, encoding);
        var rebuilt = package.LoadReport.Diagnostics.Where(d => d.Code == "catalog-rebuilt").Select(d => d.Script).ToArray();
        if (dropLiteral || dropVariable)
        {
            var rejected = Assert.Single(package.LoadReport.Diagnostics, d => d.Code == "catalog-load");
            Assert.Equal(dropLiteral ? "literals.json" : "variables.json", rejected.Script);
            Assert.Contains("exports 2 entries", rejected.Message, StringComparison.Ordinal);
            Assert.Contains("has 1", rejected.Message, StringComparison.Ordinal);
        }
        if (dropLiteral) Assert.Null(package.Literals);
        else
        {
            Assert.Contains("literals.json", rebuilt);
            foreach (var (file, text) in new[] { ("a", "甲\r\n乙"), ("z", "末") })
            {
                var s = LsbScript.Read(File.ReadAllBytes(Path.Combine(game, file + ".lsb")), encoding);
                package.Apply(s, file + ".lsb", resources: new([]));
                Assert.Equal(text, Assert.Single(s.Commands[1].Expressions().SelectMany(e => e.Operations).SelectMany(o => o.Operands).OfType<Operand.String>()).Value.Text);
            }
        }
        if (dropVariable) Assert.Null(package.Variables);
        else
        {
            Assert.Contains("variables.json", rebuilt);
            Assert.Equal("前", package.Variables!.Find(VariableNameKind.Variable, null, "Alpha"));
            Assert.Equal("后", package.Variables.Find(VariableNameKind.Variable, null, "Zulu"));
        }
        Assert.Empty(Directory.GetFiles(lang, "*.meta.json")); // recovery never writes into the package
        File.WriteAllText(Path.Combine(lang, "literals.vntt.meta.json"), "{}");
        Assert.Null(TranslationPackage.Load(lang, source, encoding).Literals); // an invalid present sidecar is authoritative
    }

    [Fact]
    public void ComparingAnUntranslatedComponentTagKeepsItsKeyWithoutDisablingTheTextChoice()
    {
        using var dir = new LocalizationTemporaryDirectory();
        var game = Path.Combine(dir.Path, "game"); var lang = Path.Combine(dir.Path, "zh"); Directory.CreateDirectory(game);
        var s = VariableNameCatalogTests.Script(); VariableNameCatalogTests.Declare(s, "state", 2);
        s.Commands[0].Arguments["Type"] = (byte)OperandType.String;
        s.Commands.Add(new() { Type = CommandType.GetProp, Arguments = { ["ObjName"] = ExpressionParser.Parse("\"widget\""),
            ["ObjProp"] = ExpressionParser.Parse("151"), ["VarName"] = LocalizationFixtures.S("state") } });
        foreach (string expr in new[] { "state == \"Pause\"", "GetProp(\"widget\",PR_TAG) == \"Pause\"", "AddArray(_tmp,\"Pause\")", "state = selected", "state == \"Pause\"" })
            s.Commands.Add(new() { Type = CommandType.Calc, Arguments = { ["Calc"] = ExpressionParser.Parse(expr) } });
        File.WriteAllBytes(Path.Combine(game, "page.lsb"), s.Write(LsbFileFormat.Utf8));
        var source = new DirectorySurveyFileSource(game);
        LocalizationWorkspace.Export(source, LocalizationFixtures.Encoding, lang, new() { Language = "zh", DisplayName = "zh" });
        LocalizationJson.Write(Path.Combine(lang, "literals.json"), [new() { Message = "暂停" }], LocalizationJson.Context.ListVnttEntry);
        var report = TranslationPackage.Load(lang).Apply(s, "page.lsb", resources: new([]));
        Assert.Equal(new[] { 2, 3 }, report.LiteralRejections.Where(r => r.Reason == "PropertyTag").Select(r => r.Position.CommandIndex));
        Assert.Equal(new[] { "Pause", "Pause", "暂停", "暂停" }, s.Commands.Where(c => c.Type == CommandType.Calc).SelectMany(c => c.Expressions())
            .SelectMany(e => e.Operations).SelectMany(o => o.Operands).OfType<Operand.String>().Select(arg => arg.Value.Text).Where(v => v != "widget"));
    }

    [Fact]
    public void PreservesOnlyTheResourceProducingOccurrenceOfAnExtensionlessFilenamePrefix()
    {
        using var dir = new LocalizationTemporaryDirectory();
        var game = Path.Combine(dir.Path, "game"); var lang = Path.Combine(dir.Path, "zh");
        Directory.CreateDirectory(Path.Combine(game, "audio")); File.WriteAllBytes(Path.Combine(game, "audio", "clip2.ogg"), []);
        var s = VariableNameCatalogTests.Script();
        foreach (var expr in new[] { "file = \"audio/clip\" ++ index ++ \".ogg\"", "caption = \"audio/clip\"" })
            s.Commands.Add(new() { Type = CommandType.Calc, Arguments = { ["Calc"] = ExpressionParser.Parse(expr) } });
        File.WriteAllBytes(Path.Combine(game, "page.lsb"), s.Write(LsbFileFormat.Utf8));
        var source = new DirectorySurveyFileSource(game);
        LocalizationWorkspace.Export(source, LocalizationFixtures.Encoding, lang, new() { Language = "zh", DisplayName = "zh" });
        File.Delete(Path.Combine(lang, "literals.vntt.meta.json"));
        LocalizationJson.Write(Path.Combine(lang, "literals.json"), [new() { Message = "声音" }], LocalizationJson.Context.ListVnttEntry);
        var package = TranslationPackage.Load(lang, source, LocalizationFixtures.Encoding);
        var report = package.Apply(s, "page.lsb", resources: new(source.Files.Select(f => f.Name)));
        Assert.Equal("Resource", Assert.Single(report.LiteralRejections).Reason);
        Assert.Equal(new[] { "audio/clip", ".ogg", "声音" }, s.Commands.SelectMany(c => c.Expressions()).SelectMany(e => e.Operations)
            .SelectMany(o => o.Operands).OfType<Operand.String>().Select(arg => arg.Value.Text));
    }

    [Fact]
    public void KeepsPreviewIdentifiersAndUnboundParameterSelectorsButTranslatesTextChoiceAndItsComparison()
    {
        using var dir = new LocalizationTemporaryDirectory();
        string game = Path.Combine(dir.Path, "source"), lang = Path.Combine(dir.Path, "zh");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "menu.lpm"), "<PrevMenu><Button><Item><Name>Shared</Name></Item></Button></PrevMenu>");
        var s = VariableNameCatalogTests.Script();
        var menu = new LsbCommand { Type = CommandType.PrevMenuNew };
        int bit = (int)PropertyType.PR_SOURCE - 1; s.CommandParameterMasks[(int)menu.Type][bit / 8] |= (byte)(1 << (bit % 8));
        menu.Components.Add(new(PropertyType.PR_SOURCE, ExpressionParser.Parse("\"menu.lpm\""))); s.Commands.Add(menu);
        void Calc(string text) => s.Commands.Add(new() { Type = CommandType.Calc, Arguments = { ["Calc"] = ExpressionParser.Parse(text) } });
        Calc("hidden = \"Shared\""); Calc("selection == \"Shared\"");
        s.Commands.Add(new() { Type = CommandType.Label, Arguments = { ["Name"] = LocalizationFixtures.S("next") } });
        Calc("AddArray(_tmp, \"Shared\")"); Calc("selection == \"Shared\"");
        Calc("@ParamStr[0] == \"Mode\""); Calc("mode = \"Mode\"");
        var original = s.Write(LsbFileFormat.Utf8); File.WriteAllBytes(Path.Combine(game, "a.lsb"), original);
        var source = new DirectorySurveyFileSource(game); var encoding = LocalizationFixtures.Encoding;
        LocalizationWorkspace.Export(source, encoding, lang, new() { Language = "zh", DisplayName = "zh" });
        File.Delete(Path.Combine(lang, "literals.vntt.meta.json"));
        LocalizationJson.Write(Path.Combine(lang, "literals.json"), [new() { Message = "模式" }, new() { Message = "普通选项" }], LocalizationJson.Context.ListVnttEntry);
        using var files = GameFileSystem.Open(game);
        var package = TranslationPackage.Load(lang, source, encoding);
        var report = package.Apply(s, "a.lsb", resources: LiteralResources.FromGame(files, encoding));
        Assert.Equal(new[] { "PreviewName", "PreviewName", "ParameterSelector", "ParameterSelector" }, report.LiteralRejections.Select(r => r.Reason));
        Assert.Equal(new[] { "Shared", "Shared", "普通选项", "普通选项", "Mode", "Mode" }, s.Commands.Where(c => c.Type == CommandType.Calc)
            .SelectMany(c => c.Expressions()).SelectMany(e => e.Operations).SelectMany(o => o.Operands).OfType<Operand.String>().Select(v => v.Value.Text));
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(game, "a.lsb")));
    }
}
