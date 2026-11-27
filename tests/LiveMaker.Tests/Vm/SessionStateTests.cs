using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class SessionStateTests
{
    [Fact]
    public void RestoresCabinetAndPendingEventButKeepsLatestStatusAndRegularSlots()
    {
        var scripts = new MemoryScriptSource();
        LsbCommand Cabinet(CommandType kind)
        {
            var command = Command(kind, ("Act", ExpressionParser.Parse("TRUE")), ("Targets", new List<LiveParser>()));
            command.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse("\"cab\""))); return command;
        }
        scripts.Add("main.lsb", Script(Cabinet(CommandType.SaveCabinet), Wait("TRUE", 200), Cabinet(CommandType.LoadCabinet), Wait("TRUE", 1000)));
        scripts.Add("tick.lsb", Script(Calc("ticks = ticks + 1")));
        var save = SaveIntegrationTests.Scratch(); var game = SaveIntegrationTests.Scratch();
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        using var vm = new LmVm(scripts) { Files = files }; vm.AttachSaves(new(new(), save, game));
        var unlocked = vm.Expressions.Variables.Declare("unlocked", OperandType.Integer, VariableScope.Status, () => 0);
        vm.Expressions.Variables.Declare("ticks", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Scene.Create("box", SceneObjectKind.Box, SceneGraph.BackSurface);
        vm.Scene.Create("timer", SceneObjectKind.Timer, "box");
        vm.SetProperty("timer", PropertyType.PR_DELAY, 100); vm.SetProperty("timer", PropertyType.PR_ONNOTIFY, "tick.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(100);
        var sender = vm.Scene.Create("sender", SceneObjectKind.Box); sender.Set(PropertyType.PR_ONNOTIFY, "tick.lsb");
        vm.QueueObjectEvent(sender, PropertyType.PR_ONNOTIFY); vm.Scene.Delete(sender.Name);
        var replacement = vm.Scene.Create("sender", SceneObjectKind.Image);
        files.WriteAllBytes("mem:frame", [1]); var frozen = vm.CaptureSession();
        Assert.False(File.Exists(Path.Combine(save, "save.dat")));
        vm.SaveGame(7, "later"); unlocked.SetScalar(9); files.WriteAllBytes("mem:frame", [2]);
        using var newFiles = GameFileSystem.Open(game, saveDirectory: save);
        using var restored = new LmVm(scripts) { Files = newFiles }; var connected = new VmSaveStore(new(), save, game);
        vm.WriteStatus(connected); restored.AttachSaves(connected);
        var bytes = frozen.Encode(); restored.RestoreSession(bytes.Native, bytes.Extra, frozen.Runtime, frozen.Memory);
        vm.DetachSession();
        Assert.Equal(replacement.Order, restored.Scene.Find("sender")!.Order);
        Assert.Equal(new byte[] { 1 }, newFiles.ReadAllBytes("mem:frame"));
        Assert.Equal(9, restored.Expressions.Variables.Find("unlocked")!.Variable.Get().AsInt());
        Assert.Equal("later", restored.GetSaveCaption(7));
        Assert.True(restored.Scene.InCabinet(restored.Scene.Find("timer")!));
        restored.Update(101); restored.Update(200); restored.Update(299);
        Assert.Equal(1, restored.Expressions.Evaluator.Evaluate("ticks").AsInt());
        restored.Update(300); Assert.Equal(2, restored.Expressions.Evaluator.Evaluate("ticks").AsInt());
        restored.SaveGame(8, "normal"); Assert.Equal("normal", new VmSaveStore(new(), save, game).GetCaption(8));
    }
}
