using LiveMaker.Cli;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

internal sealed class VariableNameFixture : IDisposable
{
    internal const string From = "時計塔の入口", To = "钟楼入口";
    internal string LanguageDirectory { get; }
    internal string Game { get; }
    internal GameFileSystem Files { get; }
    internal TranslationSession Translations { get; }
    internal LmVm Vm { get; }

    internal VariableNameFixture(string root)
    {
        Game = Path.Combine(root, "game"); Directory.CreateDirectory(Game);
        var translations = Path.Combine(root, "translations"); LanguageDirectory = Path.Combine(translations, "zh");
        var s = EmptyScript();
        void Var(string name, OperandType type, string init) => s.Commands.Add(new() { Type = CommandType.VarNew, LineNumber = (uint)s.Commands.Count,
            Arguments = { ["Name"] = LsbString.FromText(name, LmEncoding.Cp932), ["Type"] = (byte)type, ["InitVal"] = ExpressionParser.Parse(init), ["Scope"] = (byte)0 } });
        Var("場所", OperandType.String, "\"" + From + "\""); Var("主人公", OperandType.String, "\"旅人\"");
        Var("仲間2", OperandType.Integer, "65"); Var("仲間10", OperandType.Integer, "80"); Var("HP", OperandType.Integer, "42");
        foreach (var expr in new[] { "DBCreateTable(\"持ち物\", FALSE)", "DBAddField(\"品名\", PT_STR, 30)", "DBAddField(\"所持数\", PT_INT, 0)",
            "DBAddField(\"上限\", PT_INT, 0)", "DBAddField(\"備考\", PT_STR, 80)", "DBInsert(\"薬草\", 4, 20, \"森\")", "DBInsert(\"水晶\", 1, 5, \"洞窟\")" }) Calc(s, expr);
        Write("main", s);
        // Export three valid strings, then simulate a newer game version and a hand-curated exception.
        var stale = EmptyScript(); Calc(stale, "場所 = \"Protected\""); Calc(stale, "場所 = \"Kept\""); Calc(stale, "場所 = \"Missing\""); Write("other", stale);
        using var messages = new StringWriter(); Assert.True(CliApplication.Run(["export-vntt", Game, LanguageDirectory], messages, messages) == 0, messages.ToString());
        var package = TranslationPackage.Load(LanguageDirectory); var literals = package.Literals!;
        for (int i = 0; i < literals.Entries.Count; i++)
        {
            var a = literals.Metadata.Entries[i];
            if (a.Original == "Kept") a.Occurrences[0] = a.Occurrences[0] with { KeepOriginal = true };
            if (a.Original == From || a.Original is "Protected" or "Kept" or "Missing") literals.Entries[i] = new() { Message = a.Original == From ? To : "译 " + a.Original };
        }
        LocalizationJson.Write(Path.Combine(LanguageDirectory, "translate", "literals.json"), literals.Entries, LocalizationJson.Context.ListVnttEntry);
        LocalizationJson.Write(Path.Combine(LanguageDirectory, "meta", "literals.vntt.meta.json"), literals.Metadata, LocalizationJson.Context.LiteralMetadata);
        stale.Commands.Clear(); Calc(stale, "VarExists(\"Protected\")"); Calc(stale, "場所 = \"Kept\""); Write("other", stale);
        Directory.Delete(Path.Combine(LanguageDirectory, "translate", "scripts"), true); // A literal-only text package must still find the real current uses.
        Directory.Delete(Path.Combine(LanguageDirectory, "meta", "scripts"), true);
        SetNames(a => a.Original switch { "場所" => "地点 Location", "主人公" => "主人公", "仲間2" => "伙伴 2", "仲間10" => "伙伴 10", "持ち物" => "物品表",
            "品名" => "物品名", "所持数" => "数量 2", "上限" => "数量 10", _ => "" });
        Files = GameFileSystem.Open(Game, translationsDirectory: translations, saveDirectory: Path.Combine(root, "saves"));
        var codec = new LmEncoding(); var scripts = new VfsScriptSource(Files, codec); Translations = new(Files, scripts, codec); Translations.Select("zh");
        Vm = new(scripts) { Files = Files }; Vm.Start("main.lsb");
        for (int i = 0; i <= s.Commands.Count; i++) Vm.Update(i);
        Assert.Empty(Vm.Diagnostics.Errors);
    }
    private static LsbScript EmptyScript() { var s = new LsbScript(); for (int i = 0; i < 64; i++) s.CommandParameterMasks.Add([]); return s; }
    private static void Calc(LsbScript s, string expr) => s.Commands.Add(new() { Type = CommandType.Calc, LineNumber = (uint)s.Commands.Count, Arguments = { ["Calc"] = ExpressionParser.Parse(expr) } });
    private void Write(string name, LsbScript s) => File.WriteAllBytes(Path.Combine(Game, name + ".lsb"), s.Write(LsbFileFormat.Utf8));
    internal void SetNames(Func<VariableNameAnchor, string> alias)
    {
        var meta = LocalizationJson.Read(Path.Combine(LanguageDirectory, "meta", "variables.vntt.meta.json"), LocalizationJson.Context.VariableNameMetadata);
        LocalizationJson.Write(Path.Combine(LanguageDirectory, "translate", "variables.json"), meta.Entries.Select(a => new VnttEntry { Message = alias(a) }).ToList(), LocalizationJson.Context.ListVnttEntry);
    }
    public void Dispose() { Vm.Dispose(); Files.Dispose(); }
}

public sealed class VariableNameTests
{
    [Fact]
    public void AliasColumnsSearchNaturalSortAndLanguageReloadKeepOriginalAddresses()
    {
        using var f = new VariableNameFixture(TestArtifacts.DirectoryFor("varnames/" + Guid.NewGuid().ToString("N")));
        var v = new VariableInspector(f.Vm, new(false)) { Package = f.Translations.Package };
        BrowserSlice Browse(BrowserQuery q) => v.Browse(new(q, 0, 100));
        string[] Aliases(BrowserQuery q) => Browse(q).Lines.Select(l => l.Cells[0]!.TranslatedName).ToArray();
        var roots = new BrowserQuery(VarCategory.Global, Sort: VarColumn.TranslatedName);
        Assert.Equal(["伙伴 2", "伙伴 10", "地点 Location", "", ""], Aliases(roots));
        Assert.Equal(["地点 Location", "伙伴 10", "伙伴 2", "", ""], Aliases(roots with { Descending = true }));
        var q = new BrowserQuery(VarCategory.Global, "cAtIo", VarMatch.Name);
        foreach (var match in new[] { VarMatch.Name, VarMatch.Both })
        {
            var hit = Assert.Single(Browse(q with { Match = match }).Lines).Cells[0]!;
            Assert.Equal(("global:場所", "場所", "地点 Location"), (hit.Row.Address, hit.Name, hit.TranslatedName));
        }
        Assert.Empty(Browse(q with { Match = VarMatch.Value }).Lines); Assert.Empty(v.Inspect(new(Search: "地点")).Rows);
        v.Lock("場所"); Assert.Single(Browse(q with { Category = VarCategory.Locked }).Lines);
        Assert.Equal("table:持ち物", Assert.Single(Browse(new(Search: "物品表", Match: VarMatch.Name)).Lines).Cells[0]!.Row.Address);
        var table = new BrowserQuery(Parent: "table:持ち物", Grid: false, Sort: VarColumn.TranslatedName);
        Assert.Equal(["数量 2", "数量 2", "数量 10", "数量 10", "物品名", "物品名", "", ""], Aliases(table));
        Assert.Equal(["物品名", "物品名", "数量 10", "数量 10", "数量 2", "数量 2", "", ""], Aliases(table with { Descending = true }));
        var fields = Browse(table with { Search = "量 2", Match = VarMatch.Name }); Assert.True(fields.HasTranslatedNames);
        Assert.All(fields.Lines, l => Assert.Equal("所持数", l.Cells[0]!.Field)); Assert.Equal(2, fields.Total);
        var grid = Browse(table with { Grid = true, Search = "数量", Match = VarMatch.Name });
        Assert.Equal(["品名 · 物品名 (String)", "所持数 · 数量 2 (Integer)", "上限 · 数量 10 (Integer)", "備考 (String)"], grid.GridHeaders);
        Assert.All(grid.Lines, l => { Assert.Null(l.Cells[0]); Assert.NotNull(l.Cells[1]); Assert.NotNull(l.Cells[2]); Assert.Null(l.Cells[3]); });
        f.SetNames(a => a.Kind == VariableNameKind.Field && a.Original == "品名" ? "Item" : ""); f.Translations.Reload(); v.Package = f.Translations.Package;
        Assert.False(Browse(roots).HasTranslatedNames); Assert.Empty(Browse(q).Lines);
        Assert.True(Browse(table).HasTranslatedNames); Assert.StartsWith("品名 · Item", Browse(table with { Grid = true }).GridHeaders[0], StringComparison.Ordinal);
        f.Translations.Select(null); v.Package = null; Assert.False(Browse(table).HasTranslatedNames); Assert.Equal("品名 (String)", Browse(table with { Grid = true }).GridHeaders[0]); v.Close();
    }

    [Fact]
    public void OnlyAppliedLiteralsPairInBothDirectionsIncludingVerifiedOfflineOverlays()
    {
        using var f = new VariableNameFixture(TestArtifacts.DirectoryFor("varnames/" + Guid.NewGuid().ToString("N")));
        var v = new VariableInspector(f.Vm, new(false)) { Package = f.Translations.Package };
        BrowserSlice Read(string search, VarText mode) => v.Browse(new(new(VarCategory.Global, search, VarMatch.Value, mode, VarType.String), 0, 10));
        const string from = VariableNameFixture.From, to = VariableNameFixture.To;
        Assert.True(SpinWait.SpinUntil(() => Read(from, VarText.Original).Total == 1, 5000));
        var value = f.Vm.Expressions.Variables.Find("場所")!.Variable;
        Assert.Equal(to, value.Get().AsString()); var item = Assert.Single(Read(from, VarText.Original).Lines).Cells[0]!; Assert.Equal(from, item.Original);
        Assert.Empty(Read(from, VarText.Current).Lines); Assert.Single(Read(to, VarText.Translation).Lines); Assert.Single(Read(from, VarText.Both).Lines);
        value.Set(from); Assert.Equal(to, Assert.Single(Read(to, VarText.Translation).Lines).Cells[0]!.Translation); v.Close();
        var source = Path.Combine(f.Game, "main.lsb"); var overlay = Path.Combine(f.LanguageDirectory, "files", "main.lsb"); Directory.CreateDirectory(Path.GetDirectoryName(overlay)!);
        VariableTranslationIndex Index() => VariableTranslationIndex.Build(f.Game, LmEncoding.Cp932, f.Translations.Package!, null, _ => { }, default, f.LanguageDirectory);
        var index = Index();
        foreach (var absent in new[] { "Protected", "Kept", "Missing" }) Assert.Null(index.Counterpart(absent).Translation);
        File.Copy(source, overlay); Assert.Null(Index().Counterpart(from).Translation); // a hand-written override wins over the catalog
        var offline = LsbScript.Read(File.ReadAllBytes(source), LmEncoding.Cp932);
        f.Translations.Package!.Apply(offline, "main.lsb", resources: new(f.Files.EnumerateResourcePaths()));
        File.WriteAllBytes(overlay, offline.Write(LsbFileFormat.Utf8)); Assert.Equal(from, Index().Counterpart(to).Original);
    }
}
