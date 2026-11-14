using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class DeferredSaveTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UiSaveCommitsAfterEventTailAndDoesNotResumeDeletedMenuAfterLoad(bool splitBudget)
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 0)));
        var save = Command(CommandType.GameSave, ("No", ExpressionParser.Parse("7")), ("Caption", ExpressionParser.Parse("\"slot 8\"")), ("Page", Str("after.lsb")));
        save.NotUpdate = 0;
        source.Add("save.lsb", Script(save, Variable("SS", OperandType.String, VariableScope.Local, "GetProp(@Sender,PR_TEXT)"),
            Calc("StringToArray(SS,SS)"), Calc("SS[@ParamStr[1]]=\"saved\""), Calc("tail=tail+1")));
        source.Add("after.lsb", Script(Command(CommandType.ObjDel, ("Name", ExpressionParser.Parse("\"menu\"")))));
        using var vm = new LmVm(source); vm.Expressions.Variables.Declare("tail", OperandType.Integer, VariableScope.Global, () => 0);
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu);
        vm.SetProperty("menu", PropertyType.PR_TEXT, string.Join("\r\n", Enumerable.Range(0, 8))); vm.SetProperty("menu", PropertyType.PR_ONSELECT, "save.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.QueueObjectEvent(menu, PropertyType.PR_ONSELECT, ["slot 8", "7"]);
        if (splitBudget) { vm.Update(1, 1); Assert.Equal("", vm.GetSaveCaption(7)); }
        vm.Update(2); Assert.Equal("slot 8", vm.GetSaveCaption(7)); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("tail").AsInt());
        Assert.Null(vm.Expressions.Variables.Find("SS"));
        Assert.True(vm.LoadGame(7)); vm.Update(3); vm.Update(4);
        Assert.Empty(vm.Diagnostics.Errors); Assert.Null(vm.Scene.Find("menu"));
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("tail").AsInt());
        Assert.Equal("main.lsb", Assert.Single(vm.GetExecutionStack()).Script);
    }

    [Fact]
    public void OrdinaryYieldingSaveStillRestoresTheNextInstruction()
    {
        var source = new MemoryScriptSource();
        var save = Command(CommandType.GameSave, ("No", ExpressionParser.Parse("2")), ("Caption", ExpressionParser.Parse("\"slot\"")), ("Page", Str(""))); save.NotUpdate = 0;
        source.Add("main.lsb", Script(Variable("value", OperandType.Integer, VariableScope.Global, "1"), save, Calc("value=value+1"), Wait("TRUE", 100)));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("value").AsInt()); vm.Update(1);
        Assert.Equal(2, vm.Expressions.Evaluator.Evaluate("value").AsInt()); Assert.True(vm.LoadGame(2));
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("value").AsInt()); vm.Update(2);
        Assert.Equal(2, vm.Expressions.Evaluator.Evaluate("value").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void UnblockedLoadEventFinishesItsTailBeforeReplacingTheScene()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 1000)));
        source.Add("load.lsb", Script(Command(CommandType.GameLoad, ("No", ExpressionParser.Parse("0"))), Calc("status=status+1")));
        using var vm = new LmVm(source); vm.Expressions.Variables.Declare("status", OperandType.Integer, VariableScope.Status, () => 0);
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu); vm.SetProperty(menu.Name, PropertyType.PR_ONSELECT, "load.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.SaveGame(0, "original"); vm.QueueObjectEvent(menu, PropertyType.PR_ONSELECT);
        vm.Update(1); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("status").AsInt());
        Assert.Single(vm.GetExecutionStack()); Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void ExplicitEventWaitIsASaveBoundaryAndPreservesItsLocalArray()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 1000)));
        source.Add("save.lsb", Script(Variable("items", OperandType.Integer, VariableScope.Local, "0"), Calc("SetArray(items,8)"),
            Calc("items[7]=42"), Command(CommandType.GameSave, ("No", ExpressionParser.Parse("7")), ("Caption", ExpressionParser.Parse("\"waiting\"")), ("Page", Str(""))),
            Wait("TRUE", 100), Calc("result=items[7]")));
        using var vm = new LmVm(source); vm.Expressions.Variables.Declare("result", OperandType.Integer, VariableScope.Global, () => 0);
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu); vm.SetProperty(menu.Name, PropertyType.PR_ONSELECT, "save.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.QueueObjectEvent(menu, PropertyType.PR_ONSELECT); vm.Update(1);
        Assert.Equal("waiting", vm.GetSaveCaption(7)); Assert.True(vm.LoadGame(7));
        Assert.Contains(vm.GetExecutionStack(), frame => frame.Event && frame.WaitKind == "Wait");
        vm.Update(101); Assert.Equal(42, vm.Expressions.Evaluator.Evaluate("result").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }
}
