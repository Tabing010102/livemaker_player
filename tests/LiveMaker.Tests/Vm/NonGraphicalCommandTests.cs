using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class NonGraphicalCommandTests
{
    [Fact]
    public void CompiledConditionalMarkersAndCommentsAreInertEvenWhenNested()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(
            Variable("n", OperandType.Integer, VariableScope.Global, "0"), Command(CommandType.IFDEF), Calc("n=n+1"),
            Command(CommandType.IFNDEF), Calc("n=n+2"), Command(CommandType.ENDIF),
            Command(CommandType.Comment, ("Name", Str("ignored"))), Command(CommandType.ENDIF), Calc("n=n+4")));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        Assert.Equal(7, vm.Expressions.Evaluator.Evaluate("n").AsInt()); Assert.Empty(vm.Diagnostics.Unimplemented); Assert.Empty(vm.Diagnostics.Errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ResetDeletesOrdinaryStateAndCallFramesButRetainsStatusAndPushedValues(byte allClear)
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(Variable("n", OperandType.Integer, VariableScope.Global, "41"), Calc("PushVar(\"n\")"), Call("sub.lsb", ""), Calc("status=999")));
        source.Add("sub.lsb", Script(Command(CommandType.Reset, ("Page", new LabelReference(Str("restart.lsb"), 0)), ("AllClear", allClear))));
        source.Add("restart.lsb", Script(Calc("status=Int(VarExists(\"n\"))+@StackCount"), Calc("PopVar()"), Wait("TRUE", 100)));
        using var vm = new LmVm(source); vm.Expressions.Variables.Declare("status", OperandType.Integer, VariableScope.Status, () => 3);
        vm.Expressions.Database.Create("ordinary", false); vm.Expressions.Database.Create("durable", true);
        vm.Scene.Create("box", SceneObjectKind.Box); vm.Start("main.lsb"); vm.Update(0);
        Assert.Empty(vm.Scene.Objects); Assert.Equal("durable", Assert.Single(vm.Expressions.Database.Tables).Name); Assert.Null(vm.Expressions.Database.Active);
        Assert.Equal(0, vm.Expressions.Evaluator.Evaluate("status").AsInt()); Assert.Equal(41, vm.Expressions.Evaluator.Evaluate("n").AsInt());
        Assert.Equal(0, vm.StackDepth); Assert.Empty(vm.Expressions.Variables.ValueStack); Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void ClearReadDeletesPersistentMarksWithoutDeletingHistory()
    {
        var text = new TpWord(); text.Glyphs.Add(new CharacterGlyph(Str("A")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(text, true), Wait("TRUE", 100)));
        scripts.Add("clear.lsb", Script(Command(CommandType.ClrRead), Wait("TRUE", 100)));
        using var vm = new LmVm(scripts, new() { InstantText = true }); vm.Scene.Create("message", SceneObjectKind.Message);
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); Assert.NotEmpty(vm.ReadMarks); var count = vm.HistoryCount;
        vm.Start("clear.lsb"); vm.Update(2); Assert.Empty(vm.ReadMarks); Assert.Equal(count, vm.HistoryCount);
        vm.SaveGame(0, "cleared"); Assert.Empty(vm.Saves!.File.Entries.Single(e => e.Name == "STATUSSAVEDATA").Record!.Records("ReadMarks"));
        Assert.Empty(vm.Diagnostics.Errors);
    }
}
