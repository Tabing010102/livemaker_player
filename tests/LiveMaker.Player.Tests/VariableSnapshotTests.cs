using System.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed class VariableSnapshotTests
{
    [Fact]
    public void ComparisonUsesAddressesAndCoordinatesAndOnlyReevaluatesOnRefresh()
    {
        using var vm = new LmVm(new MemoryScriptSource()); using var session = new DebugSession(vm, new(), new(TextWriter.Null)); var v = session.Variables;
        LmVariable Add(string name, LmValue initial) => vm.Expressions.Variables.Declare(name, initial.Type, VariableScope.Global, () => initial);
        var gold = Add("Gold", 50); var rate = Add("Rate", 1.25); var flag = Add("Flag", true); var note = Add("Note", "Case"); var map = Add("Map", 0); map.Resize(2, 3);
        for (int i = 0; i < 6; i++) map.Set(i * 10, i);
        var store = vm.Expressions.Database; store.Create("T", false); var t = store.Active!; t.AddField("Points", OperandType.Integer, 0); t.Insert([12], vm.Expressions.Bytes);
        var q = new BrowserQuery(VarCategory.Global); BrowserSlice Read(VarCompare compare, bool refresh = false) => v.Browse(new(q with { Compare = compare }, 0, 20, refresh));
        Assert.Null(Read(VarCompare.All).Snapshot); v.RecordSnapshot(); gold.Set(40); rate.Set(2.5); flag.Set(false); note.Set("case");
        map.Resize(3, 2); map.Set(40, 2); map.Set(40, 3); map.Set(999, 4); t.Set("Points", 2, vm.Expressions.Bytes, 0); t.Insert([120], vm.Expressions.Bytes);
        Add("New", 12); // [2,0], [2,1], the new scalar and the new table row have no baseline
        Assert.Equal(["global:Flag", "global:Gold", "global:Map[1,0]", "global:Note", "global:Rate"], Read(VarCompare.Changed).Rows.Addresses);
        Assert.Equal(["global:Map[0,0]", "global:Map[0,1]", "global:Map[1,1]"], Read(VarCompare.Unchanged).Rows.Addresses);
        var raised = Read(VarCompare.Increased); Assert.Equal(["global:Map[1,0]", "global:Rate"], raised.Rows.Addresses);
        Assert.Equal(LmValue.From(30), raised.Lines[0].Cells[0]!.Snapshot); Assert.Equal(new(2, 6), raised.Counts[(int)VarCategory.Global]);
        Assert.Equal(["global:Gold"], Read(VarCompare.Decreased).Rows.Addresses);
        gold.Set(55); var cached = Read(VarCompare.Decreased); Assert.Equal("55", Assert.Single(cached.Lines).Cells[0]!.Display);
        Assert.Empty(Read(VarCompare.Decreased, true).Lines); vm.Expressions.Variables.Delete("Gold"); Add("Gold", 20);
        Assert.Equal(["global:Gold"], Read(VarCompare.Decreased, true).Rows.Addresses); // new Identity, same scalar address
        var filter = q with { Compare = VarCompare.Increased, Search = "> 20", Type = VarType.Integer };
        Assert.Equal(["global:Map[1,0]"], v.Browse(new(filter, 0, 20)).Rows.Addresses);
        var grid = v.Browse(new(filter with { Parent = "global:Map", Grid = true }, 0, 3));
        var line = Assert.Single(grid.Lines); Assert.Equal("1", line.Index); Assert.Equal("40", line.Cells[0]!.Display); Assert.Null(line.Cells[1]);
        var table = v.Browse(new(new(VarCategory.Table, "Points", VarMatch.Name, Compare: VarCompare.Decreased), 0, 4));
        Assert.Equal("table:T[0,0]", Assert.Single(table.Rows.Addresses)); Assert.Equal(LmValue.From(12), table.Lines[0].Cells[0]!.Snapshot);
        var byOld = new BrowserQuery(Parent: "global:Map", Grid: false, Compare: VarCompare.Unchanged, Sort: VarColumn.Snapshot);
        string[] indices = ["[0,0]", "[0,1]", "[1,1]"]; Assert.Equal(indices, v.Browse(new(byOld, 0, 4)).Lines.Select(l => l.Index));
        Assert.Equal(indices.Reverse(), v.Browse(new(byOld with { Descending = true }, 0, 4)).Lines.Select(l => l.Index));
        var frozen = byOld with { Compare = VarCompare.Increased, Sort = VarColumn.Default };
        Assert.Equal("[1,0]", Assert.Single(v.Browse(new(frozen, 0, 4)).Lines).Index);
        vm.Expressions.Variables.Delete("Map"); Add("Map", 0).Resize(3, 2);
        Assert.Equal("0", Assert.Single(v.Browse(new(frozen, 0, 4)).Lines).Cells[0]!.Display); Assert.Empty(v.Browse(new(frozen, 0, 4, true)).Lines);
        v.HideBrowser(); Assert.NotNull(Read(VarCompare.All).Snapshot); using var other = new DebugSession(vm, new(), new(TextWriter.Null));
        Assert.Null(other.Variables.Browse(new(q, 0, 1)).Snapshot); // a new game has a new DebugSession
    }

    [Fact]
    public void NarrowingCopiesAllDisplayedResultsDeduplicatesRootHitsAndHonorsTheGridMask()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false));
        var a = vm.Expressions.Variables.Declare("Hit", OperandType.String, VariableScope.Global, () => ""); a.Resize(120, 2);
        for (int i = 0; i < a.Count; i += 2) a.Set("Hit", i);
        var roots = new BrowserQuery(VarCategory.Global, "Hit"); Assert.Equal(121, v.Browse(new(roots, 0, 2)).Total);
        var info = v.RecordSnapshot(roots); Assert.Equal(240, info.Count); Assert.False(info.Limited);
        var element = roots with { Parent = "global:Hit", Grid = true, Match = VarMatch.Value }; Assert.Equal(120, v.Browse(new(element, 0, 2)).Total);
        a.Set("now", 238); a.Set("new hit", 239); // membership is frozen; the snapshot reads the latest values for that set
        Assert.Equal(120, v.RecordSnapshot(element).Count);
        var q = new BrowserQuery(VarCategory.Global, Compare: VarCompare.Unchanged, Sort: VarColumn.Snapshot, Descending: true);
        var rows = v.Browse(new(q, 0, 1)); Assert.Equal(120, rows.Total); Assert.Equal("global:Hit[119,0]", rows.Rows.Addresses[0]); Assert.Equal("now", rows.Lines[0].Cells[0]!.Snapshot!.Value.AsString());
        a.Set("another", 238); var changed = q with { Compare = VarCompare.Changed }; Assert.Equal(1, v.Browse(new(changed, 0, 2)).Total);
        Assert.Equal(1, v.RecordSnapshot(changed).Count); Assert.Empty(v.Browse(new(changed, 0, 2)).Lines);
        Assert.Equal("global:Hit[119,0]", Assert.Single(v.Browse(new(q, 0, 2)).Rows.Addresses));
        Assert.Equal(0, v.RecordSnapshot(roots with { Search = "absent" }).Count); Assert.Empty(v.Browse(new(q, 0, 4)).Lines);
    }

    [Fact]
    public void CapCountsScalarsAsWellAsCellsAndSparseComparisonsCanReachPastTheSearchBudget()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var v = new VariableInspector(vm, new(false)); var store = vm.Expressions.Variables;
        store.Declare("a", OperandType.Integer, VariableScope.Global, () => 1); var big = store.Declare("b", OperandType.Integer, VariableScope.Global, () => 0);
        int cap = VariableInspector.ElementBudget; big.Resize(cap + 10); var full = v.RecordSnapshot(); Assert.Equal(cap, full.Count); Assert.True(full.Limited);
        big.Set(2, cap - 2); big.Set(2, cap - 1); var q = new BrowserQuery(VarCategory.Global, Compare: VarCompare.Changed);
        Assert.Equal("global:b[199998]", Assert.Single(v.Browse(new(q, 0, 1)).Rows.Addresses));
        var reverse = new BrowserQuery(Parent: "global:b", Sort: VarColumn.Index, Descending: true);
        Assert.True(v.RecordSnapshot(reverse).Limited); big.Set(3, cap + 9); big.Set(3, 9); // descending capture includes the last cell, not the first ten
        Assert.Equal("global:b[200009]", Assert.Single(v.Browse(new(q, 0, 2)).Rows.Addresses));
        big.Resize(cap); Assert.False(v.RecordSnapshot(reverse with { Descending = false }).Limited);
        Assert.Equal(cap, v.Browse(new(reverse with { Compare = VarCompare.Unchanged }, 45, 2)).Total);
    }
}

[CollectionDefinition(DisableParallelization = true)]
public sealed class SnapshotCostCollection;

[Collection<SnapshotCostCollection>]
public sealed class VariableSnapshotCostTests
{
    [Fact]
    public void MeasureFullAndCappedRecordingAtSampleStartup()
    {
        string? game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME"); if (string.IsNullOrEmpty(game)) Assert.Skip("Set LM_SAMPLE_GAME for snapshot recording costs.");
        string dir = TestArtifacts.DirectoryFor("vars3-cost"); using var files = GameFileSystem.Open(game, saveDirectory: Path.Combine(dir, "saves"));
        using var vm = LmVm.FromGame(files, new() { InstantText = true });
        for (int ms = 0; ms <= 3000; ms += 16) vm.Update(ms);
        Assert.Empty(vm.Diagnostics.Errors); using var report = File.CreateText(Path.Combine(dir, "snapshot.txt"));
        report.WriteLine(FormattableString.Invariant($"G-RJ124341 v1.07, headless startup to {vm.Now} ms; {vm.InstructionCount} instructions; {vm.Location}"));
        Measure("full", false); vm.Expressions.Variables.Declare("__snapshot_capacity_fixture", OperandType.Integer, VariableScope.Global, () => 0).Resize(200_001); Measure("capped", true);

        void Measure(string label, bool capped)
        {
            // Warm the read path; isolate the measured operation from the UI, recent sampler, VM startup and VM array allocation.
            Warm(); var v = new VariableInspector(vm, new(false)); long live = GC.GetTotalMemory(true);
            long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            var result = v.RecordSnapshot(); var elapsed = Stopwatch.GetElapsedTime(start); allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            long retained = GC.GetTotalMemory(true) - live;
            Assert.Equal(capped, result.Limited); Assert.True(result.Count > 0); if (capped) Assert.Equal(200_000, result.Count);
            report.WriteLine(FormattableString.Invariant($"{label}: {result.Count} values, {elapsed.TotalMilliseconds:F3} ms, {allocated:N0} managed bytes allocated on the recording thread, {retained:N0} live managed heap delta after GC")); v.Close();
        }
        void Warm() { var v = new VariableInspector(vm, new(false)); v.RecordSnapshot(); v.Close(); }
    }
}
