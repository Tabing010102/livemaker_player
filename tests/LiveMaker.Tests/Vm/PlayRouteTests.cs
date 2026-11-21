using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Core.Vm.Automation;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class PlayRouteTests
{
    [Fact]
    public void UnknownMenuStopsWithoutActivatingTheFirstItem()
    {
        using var vm = MenuVm();
        var runner = new PlayRouteRunner(PlayRoute.Parse("""{"steps":[{"id":"branch","select":"missing"}]}"""));
        runner.Observe(vm); runner.Input(vm); vm.Update(16);
        Assert.Contains("Unmatched menu", runner.Failure, StringComparison.Ordinal);
        Assert.Equal(0, vm.Expressions.Resolve("chosen")!.Value.AsInt());
        Assert.Equal(0, runner.NextStep);
    }
    [Fact]
    public void DisabledItemsAreExcludedAndRulesDoNotConsumeOrderedSteps()
    {
        using var vm = MenuVm();
        vm.Scene.Find("menu")!.MenuItems[0].Enabled = false;
        var runner = new PlayRouteRunner(PlayRoute.Parse("""
            {"steps":[{"id":"finish","action":"stop","when":{"variables":[{"name":"chosen","value":"2"}]}}],
             "rules":[{"id":"available-branch","select":"^second$","pattern":true}]}
            """));
        runner.Observe(vm); runner.Input(vm); vm.Update(16); runner.Observe(vm);
        Assert.True(runner.Completed);
        Assert.Null(runner.Failure);
        Assert.Equal("second", runner.Result.Events[0].Choice);
        Assert.Equal(["second"], runner.Result.Events[0].Available);
    }
    [Fact]
    public void CheckpointsAndStatusAreProducedByAcceptedActions()
    {
        using var vm = MenuVm();
        var runner = new PlayRouteRunner(PlayRoute.Parse("""
            {"steps":[{"id":"branch","select":"second","slot":7},
              {"id":"done","action":"stop","when":{"variables":[{"name":"chosen","value":"2"}]}}]}
            """));
        runner.Observe(vm); runner.Input(vm); vm.Update(16); runner.Observe(vm);
        Assert.True(runner.Completed);
        Assert.Contains("branch", vm.GetSaveCaption(7), StringComparison.Ordinal);
        Assert.True(vm.LoadGame(7));
        Assert.Equal(2, vm.Expressions.Resolve("chosen")!.Value.AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void ObservationDoesNotEvaluateFunctionCallsOrAssignments()
    {
        using var vm = MenuVm();
        var table = vm.Expressions.Variables.Declare("table", OperandType.Integer, VariableScope.Status, () => 0);
        table.Resize(2, 3); table.Set(17, 5);
        Assert.True(new RouteVariable { Name = "table", Indices = [1, 2], Min = 16, Max = 18 }.Matches(vm));
        Assert.False(new RouteVariable { Name = "table", Indices = [2, 0] }.Matches(vm));
        Assert.Null(new RouteVariable { Name = "chosen = 99" }.Read(vm));
        Assert.Null(new RouteVariable { Name = "Random(100)" }.Read(vm));
        Assert.Equal(0, vm.Expressions.Resolve("chosen")!.Value.AsInt());
    }
    [Fact]
    public void BeforeSelectCheckpointRestoresAnUnconsumedMapChoice()
    {
        using var vm = MenuVm();
        var runner = new PlayRouteRunner(PlayRoute.Parse("""{"steps":[{"id":"map","select":"second","slot":15,"beforeSelect":true}]}"""));
        runner.Input(vm); vm.Update(16); runner.Observe(vm);
        Assert.True(runner.Completed); Assert.Equal(2, vm.Expressions.Resolve("chosen")!.Value.AsInt());
        var native = vm.Saves!.File.Entries.Single(e => e.Name == "GAMESAVEDATA15").Record!;
        Assert.Empty(native.Record("Scene").Records("PendingEvents"));
        Assert.True(vm.LoadGame(15)); Assert.Equal(0, vm.Expressions.Resolve("chosen")!.Value.AsInt());
        Assert.True(vm.SelectMenu("menu", 0)); vm.Update(32); Assert.Equal(1, vm.Expressions.Resolve("chosen")!.Value.AsInt());
    }
    [Fact]
    public void WaitingStepsHaveBoundedFailureAndDoNotCountAsSuccess()
    {
        using var vm = MenuVm();
        var runner = new PlayRouteRunner(PlayRoute.Parse("""
            {"stepTimeoutMs":10,"steps":[{"id":"missing","action":"wait","when":{"component":"absent"}}]}
            """));
        runner.Observe(vm); vm.Update(16); runner.Observe(vm);
        Assert.False(runner.Completed); Assert.Equal("Timed out: missing", runner.Failure);
    }
    [Theory]
    [InlineData("""{"steps":[{"id":"cheat","action":"set-variable"}]}""")]
    [InlineData("""{"steps":[{"id":"typo","select":"first","variable":"x"}]}""")]
    [InlineData("""{"steps":[{"id":"ambiguous","select":"first","index":0}]}""")]
    public void RouteRejectsUnsupportedOrAmbiguousOperations(string json) => Assert.ThrowsAny<Exception>(() => PlayRoute.Parse(json));

    private static LmVm MenuVm()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Wait("TRUE", 10000)));
        scripts.Add("choice.lsb", Script(Calc("chosen = @SelIndex + 1")));
        var vm = new LmVm(scripts);
        vm.Expressions.Variables.Declare("chosen", OperandType.Integer, VariableScope.Global, () => 0);
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu);
        vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "first\r\nsecond");
        vm.SetProperty(menu.Name, PropertyType.PR_ONSELECT, "choice.lsb");
        vm.Start("main.lsb"); vm.Update(0); return vm;
    }
}
