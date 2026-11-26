using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;

namespace LiveMaker.Tests.Localization;

public sealed class PropertyAndNameTests
{
    [Fact]
    public void PropertyConstantsIncludeComponentsSetPropAndCompiledFunctionsWithoutRewritingSharedTemporaries()
    {
        var script = LocalizationFixtures.Script();
        script.Commands.Clear();
        script.ParameterStreamSize = 32;
        script.CommandParameterMasks.Clear();
        for (var i = 0; i < 64; i++) script.CommandParameterMasks.Add(new byte[32]);
        var bit = (int)PropertyType.PR_TEXT - 1;
        script.CommandParameterMasks[(int)CommandType.Menu][bit / 8] |= (byte)(1 << (bit % 8));
        var menu = new LsbCommand { Type = CommandType.Menu, LineNumber = 1 };
        menu.Components.Add(new(PropertyType.PR_TEXT, LocalizationFixtures.Literal(new Operand.String(LocalizationFixtures.S("一\r\n二")))));
        script.Commands.Add(menu);
        var set = new LsbCommand { Type = CommandType.SetProp, LineNumber = 2 };
        set.Arguments.Add("ObjName", LocalizationFixtures.Literal(new Operand.String(LocalizationFixtures.S("caption"))));
        set.Arguments.Add("ObjProp", LocalizationFixtures.Literal(new Operand.Variable(LocalizationFixtures.S("PR_TEXT"))));
        set.Arguments.Add("Value", LocalizationFixtures.Literal(new Operand.String(LocalizationFixtures.S("static"))));
        script.Commands.Add(set);
        var dynamic = new LsbCommand { Type = CommandType.Menu, LineNumber = 3 };
        dynamic.Components.Add(new(PropertyType.PR_TEXT, LocalizationFixtures.Literal(new Operand.Variable(LocalizationFixtures.S("dynamic")))));
        script.Commands.Add(dynamic);
        var calc = new LsbCommand { Type = CommandType.Calc, LineNumber = 4 };
        var expression = LocalizationFixtures.Literal(new Operand.String(LocalizationFixtures.S("shared")));
        var operation = new ParserOperation { Operator = OperatorType.Function, Function = CalcFunction.SetProp, Result = LocalizationFixtures.S("____out") };
        operation.Operands.AddRange([new Operand.String(LocalizationFixtures.S("caption")), new Operand.Variable(LocalizationFixtures.S("PR_TEXT")), new Operand.Variable(LocalizationFixtures.S("____result"))]);
        expression.Operations.Add(operation);
        calc.Arguments.Add("Calc", expression);
        script.Commands.Add(calc);
        var report = new LocalizationReport();
        var catalog = ScriptLocalization.Export(script, "a.lsb", report: report);
        Assert.Equal(new[] { "一\r\n二", "static", "shared" }, catalog.Entries.Select(e => e.Message));
        Assert.All(catalog.Entries, entry => { Assert.Null(entry.Name); Assert.Null(entry.Names); });
        Assert.Equal(1, report.PropertyKinds["component expression"]);
        Assert.Equal("pr-text-expression", Assert.Single(report.Diagnostics).Code);
        for (var i = 0; i < catalog.Entries.Count; i++) catalog.Entries[i] = catalog.Entries[i] with { Message = i switch { 0 => "翻译\n新行", 1 => @"翻译\n文字", _ => "翻译\r\n新行" } };
        var result = ScriptLocalization.Apply(script, "a.lsb", catalog);
        Assert.Equal((3, 3, 0), (result.Accepted, result.Changed, result.Rejected));
        Assert.Equal("shared", Assert.IsType<Operand.String>(expression.Operations[0].Operands[0]).Value.Text);
        Assert.Equal("翻译\r\n新行", Assert.IsType<Operand.String>(operation.Operands[2]).Value.Text);
        Assert.Equal(@"翻译\n文字", ScriptLocalization.Export(script, "a.lsb").Entries[1].Message);
        Assert.Equal("翻译\r\n新行", ScriptLocalization.Export(LsbScript.Read(script.Write(), LocalizationFixtures.Encoding), "a.lsb").Entries[0].Message);
    }

    [Fact]
    public void MissingNameIsReportedAndAbsentTableUsesFilenameFallback()
    {
        var script = LocalizationFixtures.Script();
        var report = new LocalizationReport();
        var missing = NameTable.Parse("画像\t文字列\nother.gal\t別\\n\n");
        Assert.Null(ScriptLocalization.Export(script, "a.lsb", missing, report).Entries[0].Name);
        Assert.Equal("name-missing", Assert.Single(report.Diagnostics).Code);
        Assert.Equal("hero", ScriptLocalization.Export(script, "a.lsb").Entries[0].Name);
    }

    [Fact]
    public void MultiNamesKeepOrdinalMappingAndConflictsLeaveOriginalTsvValues()
    {
        var script = LocalizationFixtures.Script();
        var word = script.Commands[0].Text!;
        word.Glyphs.Insert(1, new EventGlyph(LocalizationFixtures.S("NAMELABEL\r\nother")));
        word.Glyphs.Insert(2, new VariableGlyph(true) { Expression = LocalizationFixtures.S("DBDirectGetStr(\"DB名前代替\",\"画像\",\"other.gal\",FALSE,FALSE,\"文字列\",\"\")") });
        var table = NameTable.Parse("画像\t文字列\n" + "dir\\hero.gal\t勇者\\n\nother.gal\t友人\\n\n");
        var catalog = ScriptLocalization.Export(script, "a.lsb", table);
        Assert.Null(catalog.Entries[0].Name);
        Assert.Equal(new[] { "勇者", "友人" }, catalog.Entries[0].Names);
        catalog.Entries[0] = catalog.Entries[0] with { Names = ["主角", "朋友"] };
        var names = new NameTranslationMap();
        Assert.Equal(0, ScriptLocalization.Apply(script, "a.lsb", catalog, names).Rejected);
        var report = new LocalizationReport();
        Assert.Contains("dir\\hero.gal\t主角\\n", table.Translate(names.Resolve(report)), StringComparison.Ordinal);
        names.Add("勇者", "勇士");
        var mapping = names.Resolve(report);
        Assert.False(mapping.ContainsKey("勇者"));
        Assert.Equal("name-conflict", Assert.Single(report.Diagnostics).Code);
        Assert.Contains("dir\\hero.gal\t勇者\\n", table.Translate(mapping), StringComparison.Ordinal);
        Assert.Contains("other.gal\t朋友\\n", table.Translate(mapping), StringComparison.Ordinal);
    }
}
