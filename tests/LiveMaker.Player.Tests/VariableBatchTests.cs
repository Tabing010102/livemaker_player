using System.Diagnostics;
using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed class VariableBatchTests
{
    [Fact]
    public void ClipboardKeepsEmptyAndLongValuesAndMultilineSetCommandsRoundTrip()
    {
        using var vm = new LmVm(new MemoryScriptSource()); using var session = new DebugSession(vm, new(), new(TextWriter.Null));
        string full = new string('界', 400) + "\r\n\"C:\\new\"\n鈴";
        var store = vm.Expressions.Variables; store.Declare("A", OperandType.String, VariableScope.Global, () => "");
        var b = store.Declare("B", OperandType.String, VariableScope.Global, () => full); var v = session.Variables; var s = Select(v, new(VarCategory.Global));
        Assert.Equal("\r\n" + full.ReplaceLineEndings("↵"), v.CopySelection(s, 5)); Assert.Equal("global:A\r\nglobal:B", v.CopySelection(s, 6));
        var commands = v.CopySelection(s, 7).Split("\r\n"); Assert.Equal(2, commands.Length); b.Set(""); Assert.True(session.Command(commands[1]).Success); Assert.Equal(full, b.Get().AsString());
    }
    private static BrowserSelection Select(VariableInspector v, BrowserQuery q, params string[] addresses)
    {
        var rows = v.Browse(new(q, 0, 0, true)).Rows;
        var set = addresses.Length == 0 ? RowSet.All : RowSet.FromIndices(addresses.Select(a => rows.Locations[a]));
        return new(rows, set, 0, 0);
    }

    [Fact]
    public void IntervalsSplitJoinAndRemapByAddressOrFlatIndex()
    {
        var ranges = RowSet.All.With(10, 999_980, false, 1_000_000);
        Assert.Equal([new(0, 9), new(999_981, 999_999)], ranges.Intervals(1_000_000));
        var merged = ranges.With(8, 999_983, true, 1_000_000); Assert.Equal(new(0, 999_999), Assert.Single(merged.Intervals(1_000_000)));
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false)); var store = vm.Expressions.Variables;
        foreach (var name in new[] { "a", "b", "c", "d" }) store.Declare(name, OperandType.Integer, VariableScope.Global, () => 1);
        var q = new BrowserQuery(VarCategory.Global); var s = Select(v, q, "global:b", "global:d") with { Focus = 3 };
        store.Delete("b"); store.Declare("e", OperandType.Integer, VariableScope.Global, () => 1);
        var mapped = v.Browse(new(q with { Descending = true }, 0, 10, true, Selection: s)).Mapped!;
        Assert.Equal(1, mapped.Focus); Assert.Equal([1], mapped.Chosen.Indices(mapped.Rows.Total));
        var array = store.Find("a")!.Variable; array.Resize(10, 4);
        var grid = Select(v, new(Parent: "global:a")) with { Chosen = RowSet.FromIndices([2, 5]), Focus = 5, Column = 1 };
        array.Resize(10, 3); var flat = v.Browse(new(new(Parent: "global:a", Grid: false, Descending: true), 0, 2, Selection: grid));
        Assert.Equal([8, 20], flat.Mapped!.Chosen.Indices(30)); Assert.Equal("global:a[7,0]", flat.Selection!.Row.Address);
        var filtered = Select(v, q with { Type = VarType.Integer, Search = "1", Match = VarMatch.Value });
        var d = store.Find("d")!.Variable; d.Set(4); v.Batch(filtered, new(BatchOperation.Add, "10"), true);
        Assert.Equal(4, d.Get().AsInt()); Assert.Equal(11, store.Find("e")!.Variable.Get().AsInt());
    }

    [Fact]
    public void PreviewReportsTypedResultsAndEverySkipWithoutChangingValues()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false)); var store = vm.Expressions.Variables;
        LmVariable Add(string name, OperandType type, LmValue value) => store.Declare(name, type, VariableScope.Global, () => value);
        Add("I", OperandType.Integer, -3); Add("F", OperandType.Float, 0.5); Add("B", OperandType.Boolean, true); Add("S", OperandType.String, "abc");
        Add("Arr", OperandType.Integer, 0).Resize(2); Add("overflow", OperandType.Integer, int.MaxValue); Add("gone", OperandType.Integer, 10);
        vm.Expressions.Database.Create("T", false); var t = vm.Expressions.Database.Active!; t.AddField("s", OperandType.String, 2); t.Insert(["a"], vm.Expressions.Bytes);
        var selected = Select(v, new(), "global:I", "global:F", "global:B", "global:S", "global:Arr", "global:overflow", "global:gone", "system:@PI", "table:T"); store.Delete("gone");
        Dictionary<string, string> Preview(BatchOperation op, string text) => v.Batch(selected, new(op, text)).Lines.ToDictionary(l => l.Address, l => l.New);
        var add = Preview(BatchOperation.Add, "1"); Assert.Equal("-2", add["global:I"]); Assert.Equal("1.5", add["global:F"]);
        Assert.Equal("Skipped: out of range", add["global:overflow"]); Assert.Equal("Skipped: read-only", add["system:@PI"]);
        Assert.Equal("Skipped: missing", add["global:gone"]); Assert.Equal("Skipped: array or table", add["global:Arr"]); Assert.Equal(add["global:Arr"], add["table:T"]);
        foreach (var op in new[] { BatchOperation.Subtract, BatchOperation.Add, BatchOperation.Multiply })
        {
            var r = Preview(op, "3"); Assert.Equal("Skipped: wrong type", r["global:S"]); Assert.Equal(r["global:S"], r["global:B"]);
            Assert.Equal(op switch { BatchOperation.Add => "0", BatchOperation.Subtract => "-6", _ => "-9" }, r["global:I"]);
            Assert.Equal(op switch { BatchOperation.Add => "3.5", BatchOperation.Subtract => "-2.5", _ => "1.5" }, r["global:F"]);
        }
        Assert.Equal("-2", Preview(BatchOperation.Multiply, "0.5")["global:I"]); Assert.Equal("Skipped: invalid value", Preview(BatchOperation.Add, "x")["global:I"]);
        var set = Preview(BatchOperation.Set, "FALSE"); Assert.Equal("FALSE", set["global:B"]); Assert.Equal("FALSE", set["global:S"]); Assert.Equal("Skipped: invalid value", set["global:F"]);
        var inv = Preview(BatchOperation.Invert, ""); Assert.Equal("FALSE", inv["global:B"]); foreach (var name in new[] { "I", "F", "S" }) Assert.Equal("Skipped: wrong type", inv["global:" + name]);
        var table = Select(v, new(Parent: "table:T")); Assert.Equal("Skipped: too long for field", Assert.Single(v.Batch(table, new(BatchOperation.Set, "123")).Lines).New);
        Assert.Equal("Unchanged", Assert.Single(v.Batch(table, new(BatchOperation.Set, "a")).Lines).New);
        Assert.Equal("-3", v.Get("I").Value); Assert.Equal("Nothing to undo", v.Replay(false));
    }

    [Fact]
    public void RecalculateAtCommitAndReplayOnlyCellsStillMatchingAcrossConsoleAndInspector()
    {
        using var vm = new LmVm(new MemoryScriptSource()); using var audit = new StringWriter(); var port = new DebugCommandQueue { Locale = new(false) }; using var session = new DebugSession(vm, port, new(audit));
        var v = session.Variables; var a = vm.Expressions.Variables.Declare("map", OperandType.Integer, VariableScope.Global, () => 0); a.Resize(3, 3);
        var s = Select(v, new(Parent: "global:map")) with { Chosen = RowSet.FromIndices([0, 2]), Column = 1 };
        var op = new BatchInput(BatchOperation.Add, "10", AllColumns: true);
        Assert.Equal(6, v.Batch(s, op).Changed); a.Set(5, 7); Assert.True(session.ApplyBatch(s, op).Success); Assert.Equal(15, a.Get(7).AsInt());
        Assert.Equal(0, a.Get(4).AsInt()); a.Set(20, 2);
        Assert.Equal("Undo: restored 5; 1 changed by the game, left as is", session.Command("undo").Text); Assert.Equal(5, a.Get(7).AsInt());
        Assert.Equal("Redo: changed 5", session.Command("redo").Text); Assert.Equal(20, a.Get(2).AsInt()); Assert.Equal(15, a.Get(7).AsInt());
        Assert.Contains("global:map[2,1]: 5 → 15", audit.ToString(), StringComparison.Ordinal);
        var current = new BatchInput(BatchOperation.Set, "10", AlsoLock: true); var report = v.Batch(s, current, true); Assert.Equal((1, 1), (report.Changed, report.Unchanged));
        a.Set(123, 1); a.Set(123, 7); Assert.Equal(10, a.Get(1).AsInt()); Assert.Equal(10, a.Get(7).AsInt());
        Assert.True(session.Command("set map[0,1] 42").Success); a.Set(0, 1); Assert.Equal(42, a.Get(1).AsInt());
        Assert.Equal("Undo: global:map[0,1]: 42 → 10", v.Replay(false)); a.Set(1, 1); Assert.Equal(10, a.Get(1).AsInt());
        session.Command("unlock all"); a.Set(12, 7); Assert.Contains("1 changed by the game", v.Replay(false), StringComparison.Ordinal); a.Set(8, 1); Assert.Equal(10, a.Get(1).AsInt());
        Assert.Equal("Locked 1 items", v.Batch(s, new(BatchOperation.Lock, "88"), true).Summary); a.Set(0, 7); Assert.Equal(88, a.Get(7).AsInt());
        Assert.Equal("Unlocked 2 items", v.Batch(s, new(BatchOperation.Unlock), true).Summary); a.Set(1, 7); Assert.Equal(1, a.Get(7).AsInt());
    }

    [Fact]
    public void LockWithDraftIsOneStepAndHistoryIsBoundedAndBranched()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false)); var a = vm.Expressions.Variables.Declare("HP", OperandType.Integer, VariableScope.Global, () => 1);
        v.Lock("HP", "90"); Assert.Contains("90 → 1", v.Replay(false), StringComparison.Ordinal); Assert.Equal("No locks", v.Locks());
        v.Replay(true); a.Set(3); Assert.Equal(90, a.Get().AsInt()); v.Unlock("HP"); v.Replay(false); a.Set(10); Assert.Equal(90, a.Get().AsInt());
        v.Unlock("all"); Assert.Equal("Nothing to redo", v.Replay(true));
        for (int i = 1; i <= 110; i++) v.Set("HP", i.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < 100; i++) v.Replay(false); Assert.Equal(10, a.Get().AsInt()); Assert.Equal("Nothing to undo", v.Replay(false));
        v.Replay(true); a.Set(1000); Assert.Equal("Redo: changed 0; 1 changed by the game, left as is", v.Replay(true));
        var old = v.Get("HP"); vm.Expressions.Variables.Delete("HP"); vm.Expressions.Variables.Declare("HP", OperandType.String, VariableScope.Global, () => "s");
        Assert.Throws<FormatException>(() => v.Set(old.Address, "1", old)); Assert.Throws<FormatException>(() => v.Set(old.Address, "1", v.Get("HP") with { Context = "other.lsb" }));
    }

    [Fact]
    public void MillionElementSelectAllCapsPreviewAndTwoHundredThousandWritesAreOneStep()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false)); var a = vm.Expressions.Variables.Declare("a", OperandType.Integer, VariableScope.Global, () => 0);
        a.Resize(1_000_000); var s = Select(v, new(Parent: "global:a")); Assert.Null(s.Rows.Order); Assert.Single(s.Chosen.Intervals(s.Rows.Total));
        Assert.True(v.Batch(s, new(BatchOperation.Add, "1"), true).Limited); Assert.Equal(0, a.Get().AsInt());
        a.Resize(200_000); var op = new BatchInput(BatchOperation.Add, "10"); var preview = v.Batch(s, op);
        Assert.Equal(200_000, preview.Total); Assert.Equal("…and 199,801 more", preview.Lines[^1].Address); Assert.Equal(200, preview.Lines.Length);
        List<string> log = []; var time = Stopwatch.StartNew(); var batch = v.Batch(s, op, true, log.Add); time.Stop();
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("vars2-perf"), "batch.txt"), FormattableString.Invariant($"200,000 Integer array elements, Add 10, commit including history and audit: {time.Elapsed.TotalMilliseconds:F1} ms"));
        Assert.Equal(22, log.Count); Assert.Equal("…and 199,980 more", log[^1]); Assert.Equal(200_000, batch.Changed); Assert.All(a.Values, value => Assert.Equal(10, value.AsInt()));
        Assert.Equal("Undo: restored 200,000", v.Replay(false)); Assert.Equal(0, a.Get(199_999).AsInt()); Assert.Equal("Nothing to undo", v.Replay(false));
    }
}
