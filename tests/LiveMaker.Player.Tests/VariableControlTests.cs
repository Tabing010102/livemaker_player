using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed class VariableControlTests
{
    [Fact]
    public void ControlGetResolvesScalarsArraysAndTablesWithPersistentMetadata()
    {
        using var vm = new LmVm(new MemoryScriptSource());
        var inspector = new VariableInspector(vm, new(false));
        vm.Expressions.Variables.Declare("HP", OperandType.Integer, VariableScope.Global, () => 100);
        vm.Expressions.Variables.Declare("ClearFlag", OperandType.Boolean, VariableScope.Status, () => false);
        var array = vm.Expressions.Variables.Declare("Arr", OperandType.Integer, VariableScope.Status, () => 0); array.Resize(3); array.Set(42, 1);
        vm.Expressions.Database.Create("Score", true); var table = vm.Expressions.Database.Active!;
        table.AddField("Points", OperandType.Integer, 0); table.AddField("Name", OperandType.String, 20); table.Insert([7, "A"], vm.Expressions.Bytes);

        var hp = inspector.ControlGet("global:HP"); Assert.Equal("global:HP", hp.Address); Assert.Equal("integer", hp.Type); Assert.Equal("100", hp.Value); Assert.False(hp.Persistent);
        var flag = inspector.ControlGet("status:ClearFlag"); Assert.True(flag.Persistent); Assert.Equal("status", flag.Category);
        var element = inspector.ControlGet("status:Arr[1]"); Assert.Equal("42", element.Value); Assert.True(element.Persistent); Assert.False(element.Expandable);
        var cell = inspector.ControlGet("table:Score[0,1]"); Assert.Equal("A", cell.Value); Assert.Equal("Name", cell.Field); Assert.Equal("table", cell.Category); Assert.True(cell.Persistent);
    }

    [Fact]
    public void ControlFindSupportsCategoriesTypesValuesAndRealPaging()
    {
        using var vm = new LmVm(new MemoryScriptSource());
        var inspector = new VariableInspector(vm, new(false));
        vm.Expressions.Variables.Declare("HP", OperandType.Integer, VariableScope.Global, () => 150);
        vm.Expressions.Variables.Declare("Other", OperandType.Integer, VariableScope.Global, () => 5);
        var array = vm.Expressions.Variables.Declare("Values", OperandType.Integer, VariableScope.Global, () => 0); array.Resize(4); array.Set(220, 2);
        vm.Expressions.Variables.Declare("Flag", OperandType.Boolean, VariableScope.Status, () => true);

        var globals = inspector.ControlFind(new(Category: "global", Type: "integer", Limit: 1));
        Assert.Single(globals.Rows); Assert.True(globals.HasMore); Assert.Equal(2, globals.Total);
        var values = inspector.ControlFind(new(Search: ">100", Category: "global", Match: "value", Limit: 20));
        Assert.Contains(values.Rows, row => row.Address == "global:HP"); Assert.Contains(values.Rows, row => row.Address == "global:Values[2]");
        var children = inspector.ControlFind(new(Parent: "global:Values", Offset: 1, Limit: 2));
        Assert.Equal(2, children.Rows.Length); Assert.Equal("global:Values[1]", children.Rows[0].Address); Assert.True(children.HasMore);
        var persistent = inspector.ControlFind(new(Category: "persistent", Limit: 20));
        Assert.Contains(persistent.Rows, row => row.Address == "status:Flag");
    }

    [Fact]
    public void ControlSetLockAndUnlockExposeActualValuesAndBlockedCounts()
    {
        using var vm = new LmVm(new MemoryScriptSource());
        var inspector = new VariableInspector(vm, new(false));
        var value = vm.Expressions.Variables.Declare("HP", OperandType.Integer, VariableScope.Global, () => 1);
        inspector.Set("global:HP", "9"); Assert.Equal(9, vm.Expressions.Resolve("HP")!.Value.AsInt());
        inspector.Lock("global:HP", "12");
        var locked = inspector.ControlGet("global:HP"); Assert.True(locked.Locked); Assert.Equal("12", locked.LockValue);
        value.Set(3); var locks = inspector.ControlLocks(); Assert.Equal("global:HP", Assert.Single(locks).Address); Assert.True(locks[0].Blocked > 0);
        inspector.Unlock("global:HP"); Assert.Empty(inspector.ControlLocks());
    }

    [Fact]
    public void BothMatchesNameOrValueAndNumericGrammarDoesNotSearchContainerSummaries()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var inspector = new VariableInspector(vm, new(false));
        vm.Expressions.Variables.Declare("HP", OperandType.Integer, VariableScope.Global, () => 150);
        var array = vm.Expressions.Variables.Declare("Values", OperandType.Integer, VariableScope.Global, () => 0); array.Resize(100); array.Set(75, 50);
        Assert.Contains(inspector.ControlFind(new(Search: "HP", Category: "global", Match: "both", Limit: 20)).Rows, row => row.Address == "global:HP");
        Assert.Contains(inspector.ControlFind(new(Search: ">= 100", Category: "global", Match: "both", Limit: 20)).Rows, row => row.Address == "global:HP");
        Assert.Contains(inspector.ControlFind(new(Search: "100..50", Category: "global", Match: "value", Limit: 20)).Rows, row => row.Address == "global:Values[50]");
        Assert.Contains(inspector.ControlFind(new(Search: "!= 150", Category: "global", Match: "value", Limit: 20)).Rows, row => row.Address == "global:Values[0]");
        Assert.DoesNotContain(inspector.ControlFind(new(Search: "1", Category: "global", Match: "value", Type: "array", Limit: 20)).Rows, row => row.Expandable);
    }

    [Fact]
    public void RecentSamplingAndMissingLocksAreVisibleAndPersistentCountsAreAccurate()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var inspector = new VariableInspector(vm, new(false));
        var hp = vm.Expressions.Variables.Declare("HP", OperandType.Integer, VariableScope.Global, () => 1);
        vm.Expressions.Variables.Declare("Flag", OperandType.Boolean, VariableScope.Status, () => true);
        inspector.ControlFind(new(Limit: 20)); hp.SetScalar(2); Thread.Sleep(380);
        var recent = inspector.ControlFind(new(Category: "recent", Limit: 20)); Assert.Contains(recent.Rows, row => row.Address == "global:HP");
        vm.Expressions.Variables.Declare("gone", OperandType.Integer, VariableScope.Local, () => 1); inspector.Lock("local:0:gone"); vm.Expressions.Variables.ReturnFrom(0);
        var locked = inspector.ControlFind(new(Category: "locked", Limit: 20)); Assert.Contains(locked.Rows, row => row.Address == "local:0:gone");
        Assert.True(locked.Counts["persistent"] >= 1);
    }
}
