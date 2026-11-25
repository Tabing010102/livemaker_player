using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed class VariableBrowserTests
{
    [Fact]
    public void IndependentSearchPlansClassifySortAndReadOnlyRequestedIntervals()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false)); var store = vm.Expressions.Variables;
        var hp = store.Declare("HP", OperandType.Integer, VariableScope.Global, () => 90);
        store.Declare("maxHP", OperandType.Integer, VariableScope.Global, () => 190);
        store.Declare("RATE", OperandType.Float, VariableScope.Status, () => 90.0);
        store.Declare("on", OperandType.Boolean, VariableScope.Global, () => true);
        var a = store.Declare("map", OperandType.Integer, VariableScope.Global, () => 0); a.Resize(2, 3); a.Set(90, 4);
        vm.Expressions.Database.Create("scores", false); var t = vm.Expressions.Database.Active!; t.AddField("points", OperandType.Integer, 4); t.Insert([90], vm.Expressions.Bytes);
        string[] Addresses(BrowserSlice s) => s.Lines.Select(l => l.Cells.Single()!.Row.Address).ToArray();
        var q = new BrowserQuery(Search: "90.0", Match: VarMatch.Value);
        Assert.Equal(["global:HP", "global:map[1,1]", "status:RATE", "table:scores[0,0]"], Addresses(v.Browse(new(q, 0, 10))));
        hp.Set(15); a.Set(90, 5);
        var unchanged = v.Browse(new(q, 0, 2)); Assert.Equal(4, unchanged.Total); Assert.Equal("15", unchanged.Lines[0].Cells[0]!.Display);
        var refreshed = v.Browse(new(q, 0, 10, true)); Assert.DoesNotContain("global:HP", Addresses(refreshed)); Assert.Contains("global:map[1,2]", Addresses(refreshed));
        Assert.Equal(["global:maxHP", "global:HP"], Addresses(v.Browse(new(new(VarCategory.Global, "hp", VarMatch.Name, Type: VarType.Integer, Sort: VarColumn.Value, Descending: true), 0, 4))));
        Assert.Empty(Addresses(v.Browse(new(new(VarCategory.Global, "1", VarMatch.Value, Type: VarType.Boolean), 0, 4))));
        Assert.Equal(["global:on"], Addresses(v.Browse(new(new(VarCategory.Global, "true", VarMatch.Value, Type: VarType.Boolean), 0, 4))));
        var table = v.Browse(new(new(Parent: "table:scores", Search: "PoIn", Match: VarMatch.Name), 0, 4)); Assert.True(table.Grid); Assert.Equal("points (Integer)", Assert.Single(table.GridHeaders));
        Assert.Equal("table:scores[0,0]", table.Lines[0].Cells[0]!.Row.Address);
        a.Resize(1_000_000); a.Set(9461, 199_999); a.Set(9461, 200_000);
        var deep = v.Browse(new(new(VarCategory.Global, "9461", VarMatch.Value), 0, 5)); Assert.True(deep.Limited); Assert.Equal(["global:map[199999]"], Addresses(deep));
        var last = v.Browse(new(new(Parent: "global:map"), 999_996, 100, Locate: "global:map[999999]"));
        Assert.Equal(1_000_000, last.Total); Assert.Equal(4, last.Lines.Length); Assert.Equal(999_999, last.Located); Assert.Equal("global:map[999999]", last.Selection!.Row.Address);
    }

    [Fact]
    public void NameSortOrdersNumberedIdentifiersAndEachCoordinateNaturally()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false)); var store = vm.Expressions.Variables;
        var ten = store.Declare("地図10", OperandType.String, VariableScope.Global, () => "");
        var nine = store.Declare("地図9", OperandType.String, VariableScope.Global, () => "");
        foreach (var name in new[] { "地図100000000000000000000", "地図99999999999999999999", "地図８" }) store.Declare(name, OperandType.Integer, VariableScope.Global, () => 0);
        var map = store.Declare("地図45A", OperandType.Integer, VariableScope.Global, () => 0); map.Resize(12, 12);
        const string parent = "global:地図45A";
        string[] elements = [parent + "[1,2]", parent + "[1,10]", parent + "[2,4]", parent + "[11,1]"];
        long now = 0;
        string[] Addresses(BrowserQuery query) => v.Browse(new(query, 0, 20), now).Lines.Select(l => l.Cells.Single()!.Row.Address).ToArray();

        Assert.Equal(["global:地図８", "global:地図9", "global:地図10", parent, "global:地図99999999999999999999", "global:地図100000000000000000000"], Addresses(new(VarCategory.Global)));
        nine.Set("item2"); foreach (var (row, col) in new[] { (11, 1), (2, 4), (1, 10), (1, 2) }) map.Set(90, map.Offset([row, col]));
        now += 350;
        var values = new BrowserQuery(VarCategory.Global, "90", VarMatch.Value);
        Assert.Equal(elements, Addresses(values));
        Assert.Equal(elements.Reverse(), Addresses(values with { Sort = VarColumn.Name, Descending = true }));
        var indices = values with { Parent = parent, Grid = false, Sort = VarColumn.Index };
        Assert.Equal(elements, Addresses(indices)); Assert.Equal(elements.Reverse(), Addresses(indices with { Descending = true }));

        ten.Set("item10"); now += 350;
        string[] changed = ["global:地図9", "global:地図10", .. elements];
        foreach (var address in changed.Reverse()) v.Lock(address);
        Assert.Equal(changed, Addresses(new(VarCategory.Locked)));
        Assert.Equal(changed.Reverse(), Addresses(new(VarCategory.Locked, Sort: VarColumn.Name, Descending: true)));
        Assert.Equal("global:地図10", Addresses(new(VarCategory.Recent))[0]); // newest change still wins by default
        Assert.Equal(changed, Addresses(new(VarCategory.Recent, Sort: VarColumn.Name)));
        Assert.Equal(["global:地図9", "global:地図10"], Addresses(new(VarCategory.Global, Type: VarType.String, Sort: VarColumn.Value)));
    }

    [Fact]
    public void RecentlyChangedTracksVisibleSessionsWithinBudgetAndExpiresInRecencyOrder()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false)); var s = vm.Expressions.Variables;
        var a = s.Declare("a", OperandType.Integer, VariableScope.Global, () => 0); var b = s.Declare("b", OperandType.String, VariableScope.Local, () => "Before");
        var big = s.Declare("big", OperandType.Integer, VariableScope.Global, () => 0); big.Resize(VariableInspector.ElementBudget + 1);
        var small = s.Declare("small", OperandType.Integer, VariableScope.Global, () => 0); small.Resize(2);
        var request = new BrowserRequest(new(VarCategory.Recent), 0, 20);
        Assert.Equal(0, v.Browse(request, 100).Total); a.Set(10); big.Set(10); small.Set(10, 1);
        Assert.Equal(2, v.Browse(request, 450).Total); b.Set("After");
        var recent = v.Browse(request with { Locate = "local:0:b" }, 800); Assert.True(recent.RecentLimited); Assert.Equal(3, recent.Total);
        Assert.Equal("local:0:b", recent.Lines[0].Cells[0]!.Row.Address); Assert.Equal(["After", "Before"], recent.Options);
        v.HideBrowser(); a.Set(80); var later = v.Browse(request, 31_000); Assert.Equal(0, later.Total);
    }

    [Fact]
    public void LocksMigrateAndHandleMissingOrDeferredTargetsAndAuditCommands()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var port = new DebugCommandQueue { Locale = new(false) }; using var audit = new StringWriter();
        using var game = new DebugSession(vm, port, new(audit)); var store = vm.Expressions.Variables; var v = game.Variables;
        var local = store.Declare("score", OperandType.Integer, VariableScope.Local, () => 1);
        Assert.True(game.Command("lock score 90").Success); local.Set(12); Assert.Equal(90, local.Get().AsInt());
        Assert.Contains("1 write blocked", game.Command("locks").Text, StringComparison.Ordinal);
        store.ReturnFrom(0); v.MaintainLocks(); Assert.Contains("Target missing", v.Locks(), StringComparison.Ordinal);
        local.Set(0); Assert.Equal(0, local.Get().AsInt());
        var next = store.Declare("score", OperandType.Integer, VariableScope.Local, () => 4); v.MaintainLocks(); next.Set(17);
        Assert.Equal(90, next.Get().AsInt()); Assert.Contains("2 writes blocked", v.Locks(), StringComparison.Ordinal);
        Assert.True(game.Command("lock @TextDelay 36").Success); var system = vm.Expressions.Resolve("@TextDelay")!;
        system.Set(11); Assert.Equal(11, system.Value.AsInt()); v.MaintainLocks(); Assert.Equal(36, system.Value.AsInt());
        vm.Expressions.Database.Create("score", false); var table = vm.Expressions.Database.Active!; table.AddField("X", OperandType.Integer, 4); table.Insert([3], vm.Expressions.Bytes);
        Assert.True(game.Command("lock table:score[0,0]").Success); table.Set("X", 17, vm.Expressions.Bytes); v.MaintainLocks(); Assert.Equal(3, table.Get("X")!.Value.AsInt());
        Assert.True(game.Command("unlock @TextDelay").Success); Assert.True(game.Command("unlock all").Success); Assert.Equal("No locks", v.Locks());
        next.Set(0); Assert.Equal(0, next.Get().AsInt()); Assert.Contains("[INFO] [Console] Unlocked: system:@TextDelay", audit.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void NavigationRestoresEveryFieldAcrossMultipleLevels()
    {
        var s = new VariableNavigation(); var first = new BrowserPosition(new(VarCategory.Status, "90", VarMatch.Value, VarText.Translation, VarType.Float, Sort: VarColumn.Value, Descending: true), 222, "status:a", 3, Horizontal: 14);
        var second = new BrowserPosition(new(VarCategory.Status, Parent: "status:a", Grid: true, Sort: VarColumn.Grid, SortCell: 5), 43, "status:a[43,5]", 5, Horizontal: 270);
        s.Enter(first); s.Enter(second); Assert.Equal(second, s.Back()); Assert.Equal(first, s.Back()); Assert.Null(s.Back());
        s.Enter(first); s.Enter(second); Assert.Equal(first, s.BackTo(0)); Assert.Null(s.Back());
    }

    [Fact]
    public void SampleHpInitializerCannotOverwriteLockEvenAfterRealSlotReload()
    {
        string? game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME"); if (string.IsNullOrEmpty(game)) Assert.Skip("Set LM_SAMPLE_GAME for the real HP initializer.");
        var root = TestArtifacts.DirectoryFor("inspector-hp"); using var files = GameFileSystem.Open(game, saveDirectory: Path.Combine(root, "saves"));
        var encoding = new LmEncoding(); using var vm = new LmVm(new VfsScriptSource(files, encoding)) { Files = files };
        vm.AttachSaves(new(encoding, files.SaveDirectory, importLegacy: false)); var port = new DebugCommandQueue { Locale = new(false) };
        using var output = File.CreateText(Path.Combine(root, "hp-lock.log")); using var session = new DebugSession(vm, port, new(output));
        const string script = "変数初期化.lsb"; void Init() { vm.Start(script); for (int i = 0; i <= 4; i++) vm.Update(vm.Now + 1, 1); Assert.Equal(4, vm.Location!.Instruction); }
        Init(); var old = vm.Expressions.Variables.Find("HP")!.Variable; Assert.Equal(10, old.Get().AsInt()); Assert.True(vm.SaveGame(0, "P6-VARS HP=10"));
        Assert.True(session.Command("lock global:HP 90").Success); Init(); Assert.Equal(90, old.Get().AsInt()); Assert.Contains("1 write blocked", session.Command("locks").Text, StringComparison.Ordinal);
        Assert.True(vm.LoadGame(0)); var restored = vm.Expressions.Variables.Find("HP")!.Variable; Assert.NotSame(old, restored); Assert.Equal(10, restored.Get().AsInt());
        output.WriteLine("Slot 0 restored a new HP object with value 10."); session.Variables.MaintainLocks(); Assert.Equal(90, restored.Get().AsInt());
        Init(); Assert.Equal(90, restored.Get().AsInt()); Assert.Contains("2 writes blocked", session.Command("locks").Text, StringComparison.Ordinal);
        Assert.True(session.Command("unlock HP").Success); Init(); Assert.Equal(10, restored.Get().AsInt()); output.WriteLine("Unlocked: the same script writes 10 again.");
    }
}
