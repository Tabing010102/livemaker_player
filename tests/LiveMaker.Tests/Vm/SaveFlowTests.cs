using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class SaveFlowTests
{
    [Fact]
    public void MapRebuildLoopDoesNotAddAFramePerIterationAfterLoading()
    {
        var init = Command(CommandType.WhileInit, ("Calc", ExpressionParser.Parse("i=0"))); init.NotUpdate = 0;
        var loop = Command(CommandType.WhileLoop, ("Calc", ExpressionParser.Parse("i=i+1")), ("Start", 2u)); loop.NotUpdate = 0;
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(Wait("TRUE", 50), init,
            Command(CommandType.While, ("Calc", ExpressionParser.Parse("i<500")), ("End", 4u)), loop,
            Calc("ready=1"), Wait("TRUE", 100), Calc("ready=2")));
        using var vm = new LmVm(source);
        vm.Expressions.Variables.Declare("i", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Expressions.Variables.Declare("ready", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Start("main.lsb"); vm.Update(0); vm.SaveGame(0, "map"); vm.LoadGame(0);
        vm.Update(50);
        Assert.Equal(500, vm.Expressions.Evaluator.Evaluate("i").AsInt());
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("ready").AsInt());
        vm.Update(149); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("ready").AsInt());
        vm.Update(150); Assert.Equal(2, vm.Expressions.Evaluator.Evaluate("ready").AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void CallbackTransientMissingIsScopedAndDoesNotHideOrdinaryMissingResources()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 1000)));
        var image = Command(CommandType.ImgNew);
        image.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse("\"screen\"")));
        image.Components.Add(new(PropertyType.PR_SOURCE, ExpressionParser.Parse("\"mem:screen.gal\"")));
        source.Add("after.lsb", Script(image));
        using var files = GameFileSystem.Open(SaveIntegrationTests.Scratch());
        using var vm = new LmVm(source) { Files = files };
        vm.Start("main.lsb"); vm.Update(0); vm.SaveGame(0, "saved", "after.lsb");
        vm.LoadGame(0); vm.Update(1);
        Assert.Contains(vm.Diagnostics.ResourceNotices, n => n.Kind == "restored-transient-missing" && n.Source == "mem:screen.gal");
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, n => n.Kind == "resource" && n.Name == "mem:screen.gal");
        Assert.Equal(8, vm.Scene.Find("screen")!.Get(PropertyType.PR_WIDTH).AsInt());
        vm.RecordResourceRequest("mem:screen.gal", null); vm.ReportMissingResource("mem:screen.gal");
        Assert.Contains(vm.Diagnostics.Unimplemented, n => n.Kind == "resource" && n.Name == "mem:screen.gal");
    }
}
