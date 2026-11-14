using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class TraceCampaignTests
{
    [Fact]
    public void CheckpointRestoresStatusSlotsRandomAndMemoryWithoutBranchPollution()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 100)));
        using var vm = new LmVm(source) { Files = files }; vm.AttachSaves(new(new()));
        vm.Expressions.Variables.Declare("status", OperandType.Integer, VariableScope.Status, () => 2);
        vm.Expressions.Variables.Declare("global", OperandType.Integer, VariableScope.Global, () => 3);
        vm.Start("main.lsb"); vm.Update(16); files.WriteAllBytes("mem:test", [1, 2]); vm.SaveGame(0, "original"); vm.SaveGame(int.MaxValue, "last valid slot");
        var checkpoint = vm.CaptureCheckpoint(); var expected = vm.GetSaveFingerprint();
        for (int i = 0; i < 2; i++)
        {
            vm.Expressions.Evaluator.Evaluate("status=9"); vm.Expressions.Evaluator.Evaluate("global=8"); vm.Expressions.Evaluator.Evaluate("Random(100)");
            files.WriteAllBytes("mem:test", [9]); files.WriteAllBytes("mem:branch-only", [9]); vm.SaveGame(0, "modified"); vm.Update(vm.Now + 40);
            vm.RestoreCheckpoint(checkpoint);
            Assert.Equal(16, vm.Now); Assert.Equal(expected, vm.GetSaveFingerprint()); Assert.Equal("original", vm.GetSaveCaption(0));
            Assert.Equal("last valid slot", vm.GetSaveCaption(int.MaxValue));
            Assert.Equal(2, vm.Expressions.Evaluator.Evaluate("status").AsInt()); Assert.Equal(3, vm.Expressions.Evaluator.Evaluate("global").AsInt());
            Assert.Equal(new byte[] { 1, 2 }, files.ReadAllBytes("mem:test")); Assert.False(files.Exists("mem:branch-only"));
        }
    }
    [Fact]
    public void ChoiceCheckpointCanExploreBothBranchesAndCoverageUnionsOnlyExecutedContent()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 1000)));
        source.Add("choice.lsb", Script(Command(CommandType.If, ("Calc", ExpressionParser.Parse("@ParamStr[1]==\"0\""))),
            Indent(Call("left.lsb", "")), Command(CommandType.Else), Indent(Call("right.lsb", ""))));
        source.Add("left.lsb", Script(Calc("v=1"))); source.Add("right.lsb", Script(Calc("v=2")));
        using var vm = new LmVm(source, new() { CollectCoverage = true });
        vm.Expressions.Variables.Declare("v", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Scene.Create("menu", SceneObjectKind.Menu); vm.SetProperty("menu", PropertyType.PR_TEXT, "left\r\nright"); vm.SetProperty("menu", PropertyType.PR_ONSELECT, "choice.lsb");
        vm.Start("main.lsb"); vm.Update(0); VmCheckpoint? checkpoint = null;
        vm.AutoInput((_, _) => { checkpoint = vm.CaptureCheckpoint(); return 0; }); vm.Update(1);
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("v").AsInt()); Assert.NotNull(checkpoint);
        vm.RestoreCheckpoint(checkpoint); vm.Input.LeftDown = false; vm.AutoInput((_, _) => 1); vm.Update(vm.Now + 1);
        Assert.Equal(2, vm.Expressions.Evaluator.Evaluate("v").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
        var union = new VmCoverage(); union.MergeFrom(vm.Coverage!); Assert.Equal(4, union.Counts.Scripts);
        var report = union.Report(new[] { "main.lsb", "choice.lsb", "left.lsb", "right.lsb" }.Select(p => (p, source.Load(p))));
        Assert.Empty(report.Scripts.Missing);
        static LsbCommand Indent(LsbCommand command) { command.Indent = 1; return command; }
    }
    [Fact]
    public void DirectEntryUsesExplicitParametersAndNamedLabel()
    {
        var source = new MemoryScriptSource(); source.Add("entry.lsb", Script(Calc("v=99"), Label("target"), Calc("v=@ParamStr[0]")));
        using var vm = new LmVm(source); vm.Expressions.Variables.Declare("v", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Start("entry.lsc:target", ["7"]); vm.Update(0); Assert.Equal(7, vm.Expressions.Evaluator.Evaluate("v").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void CheckpointDoesNotApplyDeletedMenuActivationToItsSameNamedReplacement()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 1000))); source.Add("choice.lsb", Script());
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        void Menu() { vm.Scene.Create("menu", SceneObjectKind.Menu); vm.SetProperty("menu", PropertyType.PR_TEXT, "first\r\nsecond"); vm.SetProperty("menu", PropertyType.PR_ONSELECT, "choice.lsb"); }
        Menu(); vm.AutoInput(); vm.Update(1); vm.AutoInput(); vm.Update(2);
        vm.Scene.Delete("menu"); Menu();
        var checkpoint = vm.CaptureCheckpoint(); vm.RestoreCheckpoint(checkpoint);
        var strategy = new TraceChoiceStrategy(index: 1); vm.AutoInput(strategy); vm.Update(3);
        Assert.Equal(1, strategy.Accepted); Assert.Equal("second", vm.Expressions.Evaluator.Evaluate("@SelStr").AsString()); Assert.Empty(vm.Diagnostics.Errors);
    }
}
