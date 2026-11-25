using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed class VariableQuery3Tests
{
    private static LmVariable Add(LmVm vm, string name, LmValue value, VariableScope scope = VariableScope.Global) =>
        vm.Expressions.Variables.Declare(name, value.Type, scope, () => value);

    [Theory, InlineData(false), InlineData(true)]
    public void MixedRootSortsUseSemanticKeysAndAscendingTiesInEitherLanguage(bool chinese)
    {
        var scripts = new MemoryScriptSource(); scripts.Add("Room2.lsb", new()); using var vm = new LmVm(scripts); vm.Start("Room2.lsb");
        var v = new VariableInspector(vm, new(chinese)); var prefix = new BrowserQuery(Search: "probe", Match: VarMatch.Name);
        Add(vm, "probeI10", 2); Add(vm, "probeI2", 2); Add(vm, "probeF", -4.5); Add(vm, "probeBoolT", true); Add(vm, "probeBoolF", false);
        Add(vm, "probeS2", "item2"); Add(vm, "probeS10", "ITEM10"); Add(vm, "probeA9", 0).Resize(9); Add(vm, "probeA3", 0).Resize(3);
        Add(vm, "probeAB", false).Resize(2); vm.Expressions.Database.Create("probeTable", false); var t = vm.Expressions.Database.Active!;
        t.AddField("x", OperandType.Integer, 0); t.Insert([1], vm.Expressions.Bytes); t.Insert([2], vm.Expressions.Bytes);
        string Names(VarColumn col, bool desc, BrowserQuery? q = null) => string.Join(' ', v.Browse(new((q ?? prefix) with { Sort = col, Descending = desc }, 0, 100, true)).Rows.Addresses.Select(a => a[(a.LastIndexOf("probe", StringComparison.Ordinal) + 5)..]));
        Assert.Equal("I2 I10 F BoolF BoolT S2 S10 A3 A9 AB Table", Names(VarColumn.Type, false));
        Assert.Equal("Table AB A9 A3 S2 S10 BoolF BoolT F I2 I10", Names(VarColumn.Type, true));
        Assert.Equal("F I2 I10 BoolF BoolT S2 S10 AB Table A3 A9", Names(VarColumn.Value, false));
        Assert.Equal("A9 A3 AB Table S10 S2 BoolT BoolF I2 I10 F", Names(VarColumn.Value, true));
        v.Lock("probeA3[0]"); v.Lock("probeA3[2]"); v.Lock("probeBoolT"); v.Lock("probeA9[0]");
        Assert.Equal("A3 A9 BoolT AB BoolF F I2 I10 S2 S10 Table", Names(VarColumn.Locked, false));
        Assert.Equal("AB BoolF F I2 I10 S2 S10 Table A9 BoolT A3", Names(VarColumn.Locked, true));

        Add(vm, "probePlace", 1, VariableScope.AutoDestroy); Add(vm, "probePlace2", 2, VariableScope.Status); Add(vm, "probePlace2", 3, VariableScope.Local);
        Add(vm, "probePlace10", 10); var place = prefix with { Search = "probePlace" };
        string[] Addresses(VarColumn col, bool desc) => v.Browse(new(place with { Sort = col, Descending = desc }, 0, 10)).Rows.Addresses;
        string[] cat = ["global:probePlace10", "status:probePlace2", "local:0:probePlace2", "auto:0:probePlace"];
        Assert.Equal(cat, Addresses(VarColumn.Category, false)); Assert.Equal(cat.Reverse(), Addresses(VarColumn.Category, true));
        Assert.Equal([cat[3], cat[1], cat[2], cat[0]], Addresses(VarColumn.Name, false));
        Assert.Equal([cat[0], cat[1], cat[2], cat[3]], Addresses(VarColumn.Name, true));
        foreach (bool desc in new[] { false, true }) Assert.Equal([cat[3], cat[2], cat[1], cat[0]], Addresses(VarColumn.Location, desc)); // same script, then blanks
        v.Close();
    }

    [Theory, InlineData(false), InlineData(true)]
    public void LockStatusUsesTheBlockedCountAndStableStatusKeys(bool chinese)
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(chinese));
        var ten = Add(vm, "a", 1); var two = Add(vm, "b", 2); Add(vm, "active", 3); Add(vm, "gone", 4, VariableScope.Local);
        foreach (var address in new[] { "a", "b", "active", "local:0:gone", "@TextDelay" }) v.Lock(address);
        for (int i = 0; i < 10; i++) ten.Set(0); for (int i = 0; i < 2; i++) two.Set(0);
        vm.Expressions.Variables.ReturnFrom(0); v.MaintainLocks(); var q = new BrowserQuery(VarCategory.Locked, Sort: VarColumn.Location);
        string[] sorted = ["global:b", "global:a", "global:active", "system:@TextDelay", "local:0:gone"];
        Assert.Equal(sorted, v.Browse(new(q, 0, 10)).Rows.Addresses); Assert.Equal(sorted.Reverse(), v.Browse(new(q with { Descending = true }, 0, 10)).Rows.Addresses);
        v.RecordSnapshot(); var live = vm.Expressions.Resolve("@TextDelay")!; int old = live.Value.AsInt(); live.Set(old + 1); // per-frame lock, before the next restoration
        var changed = v.Browse(new(q with { Compare = VarCompare.Increased }, 0, 10));
        Assert.Equal("system:@TextDelay", Assert.Single(changed.Rows.Addresses)); Assert.Equal(LmValue.From(old), changed.Lines[0].Cells[0]!.Snapshot); v.Close();
    }

    [Theory, InlineData(false), InlineData(true)]
    public void ElementAndGridSortsUseFieldOrdinalsNaturalValuesAndIndexTies(bool chinese)
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(chinese)); vm.Expressions.Database.Create("T", false);
        var t = vm.Expressions.Database.Active!; t.AddField("Z", OperandType.Integer, 0); t.AddField("A", OperandType.String, 20); t.AddField("B", OperandType.Boolean, 1);
        t.Insert([5, "v10", true], vm.Expressions.Bytes); t.Insert([2, "V2", false], vm.Expressions.Bytes); t.Insert([5, "v2", true], vm.Expressions.Bytes);
        var q = new BrowserQuery(Parent: "table:T", Grid: false);
        int[] Rows(VarColumn col, bool desc, bool grid = false, int cell = 0)
        {
            var map = v.Browse(new(q with { Grid = grid, Sort = col, Descending = desc, SortCell = cell }, 0, 20)).Rows;
            return Enumerable.Range(0, map.Total).Select(map.Logical).ToArray();
        }
        Assert.Equal(Enumerable.Range(0, 9), Rows(VarColumn.Index, false)); Assert.Equal(Enumerable.Range(0, 9).Reverse(), Rows(VarColumn.Index, true));
        Assert.Equal([0, 3, 6, 1, 4, 7, 2, 5, 8], Rows(VarColumn.Field, false)); Assert.Equal([2, 5, 8, 1, 4, 7, 0, 3, 6], Rows(VarColumn.Field, true));
        Assert.Equal([3, 0, 6, 5, 2, 8, 4, 7, 1], Rows(VarColumn.Value, false)); Assert.Equal([1, 4, 7, 2, 8, 5, 0, 6, 3], Rows(VarColumn.Value, true));
        v.Lock("table:T[2,2]"); v.Lock("table:T[0,0]");
        Assert.Equal([0, 8, 1, 2, 3, 4, 5, 6, 7], Rows(VarColumn.Locked, false)); Assert.Equal([1, 2, 3, 4, 5, 6, 7, 0, 8], Rows(VarColumn.Locked, true));
        Assert.Equal([1, 0, 2], Rows(VarColumn.Grid, false, true)); Assert.Equal([0, 2, 1], Rows(VarColumn.Grid, true, true));
        Assert.Equal([1, 2, 0], Rows(VarColumn.Grid, false, true, 1)); Assert.Equal([0, 1, 2], Rows(VarColumn.Grid, true, true, 1));
        v.Close();
    }

    [Fact]
    public void ParallelTextAndAliasSortsKeepBlanksLastAndNameTiesAscending()
    {
        using var f = new VariableNameFixture(TestArtifacts.DirectoryFor("vars3-alias/" + Guid.NewGuid().ToString("N")));
        var q = new BrowserQuery(VarCategory.Global); Add(f.Vm, "A10", VariableNameFixture.From); Add(f.Vm, "A2", VariableNameFixture.From);
        foreach (bool zh in new[] { false, true })
        {
            var v = new VariableInspector(f.Vm, new(zh)) { Package = f.Translations.Package };
            BrowserSlice Read(VarColumn col, bool desc) => v.Browse(new(q with { Sort = col, Descending = desc }, 0, 20, true));
            Assert.True(SpinWait.SpinUntil(() => Read(VarColumn.Parallel, true).IndexProgress == 100, 5000));
            foreach (bool desc in new[] { false, true })
            {
                var rows = Read(VarColumn.Parallel, desc).Lines.Select(l => l.Cells[0]!.Name);
                Assert.Equal(desc ? ["A2", "A10", "場所", "HP", "主人公", "仲間2", "仲間10"] : new[] { "場所", "A2", "A10", "HP", "主人公", "仲間2", "仲間10" }, rows);
                Assert.Equal(["A2", "A10", "HP", "主人公"], Read(VarColumn.TranslatedName, desc).Lines.TakeLast(4).Select(l => l.Cells[0]!.Name));
            }
            var table = new BrowserQuery(Parent: "table:持ち物", Search: "物品表", Match: VarMatch.Name, Type: VarType.Table, Grid: false);
            Assert.Equal(8, v.Browse(new(table, 0, 10)).Total); // parent table alias matches every field
            v.Close();
        }
    }

    [Theory]
    [InlineData("> -2", "2 3 4")][InlineData(" >= -2 ", "1 2 3 4")][InlineData("< 2", "0 1 2")][InlineData("<=0", "0 1 2")]
    [InlineData("= 2.0", "3")][InlineData("0", "2")][InlineData("!= 4.25", "0 1 2 3")][InlineData("<>0", "0 1 3 4")][InlineData("≠0", "0 1 3 4")]
    [InlineData(" 2 .. -2 ", "1 2 3")][InlineData("－３．５．．－２", "0 1")][InlineData("＞＝ ４．２５", "4")][InlineData("＜－２", "0")][InlineData("！＝ ０", "0 1 3 4")]
    public void NumericGrammarOnlyMatchesNumericValues(string condition, string indices)
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false));
        Add(vm, "array", 0.0).Replace([-3.5, -2.0, 0.0, 2.0, 4.25]); Add(vm, "text", condition); Add(vm, "flag", true); Add(vm, condition, "literal");
        var q = new BrowserQuery(VarCategory.Global, condition);
        Assert.Equal(indices.Split(' ').Select(i => "global:array[" + i + "]"), v.Browse(new(q, 0, 20)).Rows.Addresses);
        Assert.Empty(v.Browse(new(q with { Match = VarMatch.Name }, 0, 20)).Lines);
    }

    [Fact]
    public void IncompleteConditionsStayLiteralAndNumericArrayScansAreBounded()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false));
        Add(vm, "literal>,10..,＜", "cost > and 10.. and ＜"); var a = Add(vm, "huge", 0); a.Resize(500_000); a.Set(3, 199_999); a.Set(5, 200_000);
        foreach (var incomplete in new[] { ">", "10..", "＜" }) foreach (var match in new[] { VarMatch.Name, VarMatch.Value })
            Assert.Equal("global:literal>,10..,＜", Assert.Single(v.Browse(new(new(VarCategory.Global, incomplete, match), 0, 4)).Rows.Addresses));
        var q = new BrowserQuery(VarCategory.Global, " > 2", VarMatch.Value);
        foreach (var view in new[] { q, q with { Parent = "global:huge" } })
        { var result = v.Browse(new(view, 0, 4)); Assert.True(result.Limited); Assert.Equal("global:huge[199999]", Assert.Single(result.Lines).Cells[0]!.Row.Address); }
        var byParent = q with { Parent = "global:huge", Search = "GLOBAL:HUGE", Match = VarMatch.Name, Type = VarType.Array };
        var tail = v.Browse(new(byParent, 499_999, 1)); Assert.False(tail.Limited); Assert.Null(tail.Rows.Order); Assert.Equal("[499999]", tail.Lines[0].Index);
    }
}
