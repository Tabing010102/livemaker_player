using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.Cinema;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class SessionStateTests
{
    [Fact]
    public void LoopingMotionAndPropertyMotionContinueFromTheirCurrentPhase()
    {
        var game = SaveIntegrationTests.Scratch(); File.WriteAllBytes(Path.Combine(game, "clip.lmt"), CinemaFixture.Document(111, true, 2, new(2, 3), true,
            new CinemaFixture.Track(CinemaFixture.Box(), 6)).OriginalBytes.ToArray());
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(EffectsTests.Motion("motion", PropertyType.PR_LEFT, 100, 220), Wait("TRUE", 1000)));
        using var files = GameFileSystem.Open(game); using var live = new LmVm(scripts) { Files = files };
        live.Scene.Create("target", SceneObjectKind.Box); live.Scene.Create("animation", SceneObjectKind.Box);
        live.SetProperty("animation", PropertyType.PR_SOURCE, "clip.lmt"); live.SetProperty("animation", PropertyType.PR_REPEAT, true);
        live.Start("main.lsb"); live.Update(0); live.Update(1); live.Update(111);
        var frozen = live.CaptureSession(); var bytes = frozen.Encode(); using var otherFiles = GameFileSystem.Open(game); using var restored = new LmVm(scripts) { Files = otherFiles };
        restored.RestoreSession(bytes.Native, bytes.Extra, frozen.Runtime, frozen.Memory);
        foreach (int time in new[] { 112, 196, 220, 221, 300 })
        {
            live.Update(time); restored.Update(time); Assert.Equal(live.GetSaveFingerprint(), restored.GetSaveFingerprint());
            Assert.Equal(live.Scene.Find("animation")!.Cinema!.MotionState, restored.Scene.Find("animation")!.Cinema!.MotionState);
            Assert.Equal(live.GetProperty("target", PropertyType.PR_LEFT), restored.GetProperty("target", PropertyType.PR_LEFT));
        }
    }
    [Fact]
    public void InterleavedHandlerDoesNotRebindTheCallersTextWaitToAReplacement()
    {
        var word = new TpWord(); word.Glyphs.Add(new CharacterGlyph(Str("A")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true), Calc("count=count+100"), Wait("TRUE", 500)));
        scripts.Add("event.lsb", Script(Wait("TRUE", 20), Calc("count=count+1")));
        scripts.Add("queued.lsb", Script(Calc("count=count+2")));
        using var live = new LmVm(scripts); live.Expressions.Variables.Declare("count", OperandType.Integer, VariableScope.Global, () => 0);
        live.Start("main.lsb"); live.Update(0); var sender = live.Scene.Create("sender", SceneObjectKind.Box);
        sender.Set(PropertyType.PR_ONNOTIFY, "event.lsb"); sender.Set(PropertyType.PR_ONOPENED, "queued.lsb");
        live.QueueObjectEvent(sender, PropertyType.PR_ONNOTIFY); live.Update(1);
        live.QueueObjectEvent(sender, PropertyType.PR_ONOPENED); live.Scene.Delete("message");
        var replacement = live.Scene.Create("message", SceneObjectKind.Message);
        replacement.TextPlayback = new TextPlayback(word, new("main.lsb", 0, 0), false, 1); replacement.TextPlayback.Prepare(live, replacement); live.StartTextPage(replacement, 0);
        var frozen = live.CaptureSession(); var bytes = frozen.Encode(); using var restored = new LmVm(scripts);
        restored.RestoreSession(bytes.Native, bytes.Extra, frozen.Runtime, frozen.Memory);
        foreach (int time in new[] { 2, 20, 21, 22 }) { live.Update(time); restored.Update(time); Assert.Equal(live.GetSaveFingerprint(), restored.GetSaveFingerprint()); }
        Assert.Equal(103, restored.Expressions.Variables.Find("count")!.Variable.Get().AsInt());
    }
    [Fact]
    public void ReadMarkEarnedAfterCutSurvivesWhileGlyphFadeResumesAtItsDeadline()
    {
        var word = new TpWord(); word.Glyphs.Add(new CharacterGlyph(Str("A")) { TextSpeed = unchecked((uint)-100) }); word.Glyphs.Add(new CharacterGlyph(Str("B")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var live = new LmVm(scripts); var owner = live.Scene.Create("message", SceneObjectKind.Message);
        live.SetProperty(owner.Name, PropertyType.PR_TEXTDELAY, 0); live.SetProperty(owner.Name, PropertyType.PR_DELAY, 50);
        live.Start("main.lsb"); live.Update(0); live.Update(1); live.Update(100); Assert.Empty(live.ReadMarks);
        var frozen = live.CaptureSession(); live.Update(150); var mark = Assert.Single(live.ReadMarks);
        using var resumed = new LmVm(scripts); var store = new VmSaveStore(new()); live.WriteStatus(store); resumed.AttachSaves(store);
        var bytes = frozen.Encode(); resumed.RestoreSession(bytes.Native, bytes.Extra, frozen.Runtime, frozen.Memory);
        Assert.Contains(mark, resumed.ReadMarks); var text = resumed.Scene.Find(owner.Name)!.TextPlayback!;
        Assert.True(text.Playing); resumed.Update(149); Assert.True(text.Playing); resumed.Update(150); Assert.False(text.Playing); Assert.Single(resumed.ReadMarks);
    }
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
