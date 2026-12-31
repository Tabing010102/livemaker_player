using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class TraceAcceptanceTests
{
    [Fact]
    public void CheckpointResumesWithoutConsumedControlField()
    {
        var word = new TpWord(); foreach (char c in "ABCD") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { TextSpeed = 100 });
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0); vm.Update(100);
        vm.SaveGame(0, "checkpoint");
        var entry = vm.Saves!.File.Entries.Single(e => e.Name == "LMPLAYER_VM_0");
        var json = JsonNode.Parse(entry.Data)!;
        var text = Assert.Single(json["objects"]!.AsArray())!["text"]!.AsObject();
        Assert.True(text.Remove("localizedConsumedControls"));
        entry.Data = Encoding.UTF8.GetBytes(json.ToJsonString());
        using var fresh = new LmVm(source); fresh.AttachSaves(vm.Saves); Assert.True(fresh.LoadGame(0));
        Assert.Equal("AB", fresh.Scene.Find("message")!.TextPlayback!.VisibleText);
        fresh.Update(300); Assert.Equal("ABCD", fresh.Scene.Find("message")!.TextPlayback!.VisibleText); Assert.Empty(fresh.Diagnostics.Errors);
    }
    [Fact]
    public void CoverageSeparatesSourceCallsAndDoesNotCountUnexecutedScriptsOrEmptyEnd()
    {
        var word = new TpWord(); word.Glyphs.Add(new EventGlyph(Str("\x01")));
        word.Glyphs.Add(new EventGlyph(Str("NAMELABEL\r\nname")));
        word.Glyphs.Add(new CharacterGlyph(Str("A"))); word.Glyphs.Add(new ReturnGlyph(TextBreak.Page));
        word.Glyphs.Add(new CharacterGlyph(Str("B")));
        var main = Script(Calc("Calc(\"Abs(-2)\")"), ExecutionTests.Text(word, true));
        var handler = Script(Calc("Max(1,2)")); var unused = Script(Command(CommandType.Terminate));
        var source = new MemoryScriptSource(); source.Add("main.lsb", main); source.Add("handler.lsb", handler); source.Add("unused.lsb", unused);
        using var vm = new LmVm(source, new() { CollectCoverage = true, InstantText = true });
        var box = vm.Scene.Create("message", SceneObjectKind.Message); vm.SetProperty(box.Name, PropertyType.PR_ONNOTIFY, "handler.lsb");
        vm.Start("main.lsb"); for (int now = 0; now < 5; now++) vm.Update(now);
        var report = vm.Coverage!.Report([("main.lsb", main), ("handler.lsb", handler), ("unused.lsb", unused)]);
        Assert.Equal(1, report.CompiledFunctions.Executed["Calc"]); Assert.Equal(1, report.SourceFunctions.Executed["Abs"]);
        Assert.DoesNotContain("Abs", report.CompiledFunctions.Executed.Keys); Assert.Equal(1, report.TextEvents.Executed["NAMELABEL"]);
        Assert.DoesNotContain("", report.TextEvents.Executed.Keys); Assert.Contains("Terminate", report.Commands.Missing);
        Assert.Equal(["unused.lsb"], report.Scripts.Missing); Assert.Equal(1, report.PageSegments.Covered); Assert.Equal(2, report.PageSegments.Total);
        Assert.Contains("main.lsb@1:1", report.PageSegments.Missing); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void AutomaticPagesAndRedisplayShareASourceSegmentIdentity()
    {
        var word = new TpWord(); foreach (char c in "ABCD") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())));
        var script = Script(ExecutionTests.Text(word, true)); var source = new MemoryScriptSource(); source.Add("main.lsb", script);
        using var vm = new LmVm(source, new() { CollectCoverage = true, InstantText = true });
        var box = vm.Scene.Create("message", SceneObjectKind.Message);
        vm.SetProperty(box.Name, PropertyType.PR_WIDTH, 10); vm.SetProperty(box.Name, PropertyType.PR_HEIGHT, 10); vm.SetProperty(box.Name, PropertyType.PR_FONTHEIGHT, 10);
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        Assert.Equal(2, box.TextPlayback!.PageCount);
        vm.SetProperty(box.Name, PropertyType.PR_INDEX, 1); vm.Update(2);
        vm.SetProperty(box.Name, PropertyType.PR_INDEX, 0); vm.Update(3);
        var report = vm.Coverage!.Report([("main.lsb", script)]);
        Assert.Equal(3, vm.PageCount); Assert.Equal(1, report.PageSegments.Covered); Assert.Equal(3, report.PageSegments.Executed["main.lsb@0:0"]);
    }
    [Fact]
    public void ChoicePoliciesAreRepeatableAndRejectedChoicesDoNotAdvance()
    {
        var fixedChoice = new TraceChoiceStrategy(index: 9); Assert.Equal(2, fixedChoice.Peek(3));
        var rotate = new TraceChoiceStrategy(TraceChoiceMode.Rotate, 1);
        Assert.Equal(1, rotate.Peek(3)); Assert.Equal(1, rotate.Peek(3)); rotate.Accept(); Assert.Equal(2, rotate.Peek(3));
        rotate.Accept(); Assert.Equal(0, rotate.Peek(3));
        var a = new TraceChoiceStrategy(TraceChoiceMode.Random, seed: 42); var b = new TraceChoiceStrategy(TraceChoiceMode.Random, seed: 42);
        var chosen = new HashSet<int>();
        for (int i = 0; i < 30; i++) { int pick = a.Peek(5); Assert.Equal(pick, b.Peek(5)); chosen.Add(pick); a.Accept(); b.Accept(); }
        Assert.Equal(5, chosen.Count);
    }
    [Fact]
    public void IndexedVariablesRetainLvaluesAcrossResizeAndFrameRemoval()
    {
        var variables = new VariableStore();
        variables.Declare("value", OperandType.Integer, VariableScope.Global, () => 1);
        var global = variables.Resolve("VALUE")!;
        variables.Depth = 1; variables.Declare("value", OperandType.Integer, VariableScope.Local, () => 2);
        var local = variables.Resolve("value")!; local.Variable!.Resize(2); local.Set(3);
        variables.Depth = 2; Assert.Equal(1, variables.Resolve("value")!.Value.AsInt());
        variables.Declare("nested", OperandType.Integer, VariableScope.Local, () => 4);
        variables.RemoveFrameDepth(1); variables.Depth = 1;
        Assert.Equal(4, variables.Resolve("nested")!.Value.AsInt()); Assert.Equal(1, variables.Resolve("value")!.Value.AsInt());
        global.Set(5); Assert.Equal(5, variables.Resolve("value")!.Value.AsInt());
        variables.ReturnFrom(1); Assert.Null(variables.Resolve("nested"));
        variables.Delete("value"); Assert.Null(variables.Resolve("value"));
        variables.Declare("value", OperandType.Integer, VariableScope.Global, () => 6);
        Assert.Equal(6, variables.Resolve("value")!.Value.AsInt()); Assert.Equal(5, global.Value.AsInt());
    }
    [Fact]
    public void SilentFadeClampsAtEndpointAndSuspendsWithPlayback()
    {
        byte[] data = new byte[58]; "OggS"u8.CopyTo(data); BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(6), 96000);
        data[26] = 1; data[27] = 30; "\x01vorbis"u8.CopyTo(data.AsSpan(28)); BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(40), 48000);
        var audio = new HeadlessAudioHost(); audio.Load("s", "s.ogg", data, 0); audio.Play("s", true, 0);
        audio.Update(500); Assert.True(audio.FadeOut("s", 300)); audio.Update(600);
        Assert.Equal(600, audio.GetPlayback("s").PositionMs); Assert.True(audio.GetPlayback("s").Playing);
        audio.SetPaused("s", true, 600); audio.Update(3000); audio.SetPaused("s", false, 3000); audio.Update(4000);
        Assert.Equal(800, audio.GetPlayback("s").PositionMs); Assert.False(audio.GetPlayback("s").Playing);
        audio.Play("s", true, 4000); audio.Update(4100); Assert.True(audio.GetPlayback("s").Playing);
        audio.FadeOut("s", 0); Assert.False(audio.GetPlayback("s").Playing); Assert.True(audio.FadeOut("missing", 500));
    }
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void CompletedSoundAutoscrapsWithoutPlayEndAndRepeatKeepsItAlive(bool autoscrap, bool repeat)
    {
        byte[] data = new byte[58]; "OggS"u8.CopyTo(data); BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(6), 4800);
        data[26] = 1; data[27] = 30; "\x01vorbis"u8.CopyTo(data.AsSpan(28)); BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(40), 48000);
        using var files = GameFileSystem.Open(TestResources.FixturePath("render")); files.WriteAllBytes("mem:s.ogg", data);
        var sound = Command(CommandType.Sound);
        foreach (var (property, expression) in new[] { (PropertyType.PR_NAME, "\"s\""), (PropertyType.PR_SOURCE, "\"mem:s.ogg\""),
            (PropertyType.PR_AUTOSCRAP, autoscrap ? "TRUE" : "FALSE"), (PropertyType.PR_REPEAT, repeat ? "TRUE" : "FALSE"),
            (PropertyType.PR_ONPLAYEND, "\"end.lsb\"") }) sound.Components.Add(new(property, ExpressionParser.Parse(expression)));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(sound, Wait("Exists(\"s\")", 1000)));
        scripts.Add("end.lsb", Script(Calc("ended = ended + 1")));
        using var vm = new LmVm(scripts) { Files = files };
        vm.Expressions.Variables.Declare("ended", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Start("main.lsb"); vm.Update(0); vm.Update(200); vm.Update(201);
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.Equal(autoscrap && !repeat, vm.Scene.Find("s") is null);
        Assert.Equal(!autoscrap && !repeat ? 1 : 0, vm.Expressions.Variables.Resolve("ended")!.Value.AsInt());
        if (autoscrap && !repeat) Assert.Equal(VmState.Completed, vm.State);
    }
    [Fact]
    public void AutomaticChoiceDoesNotRepeatBeforeTheScriptRemovesItsMenu()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Wait("TRUE", 1000)));
        scripts.Add("choice.lsb", Script(Calc("selected = selected + 1")));
        using var vm = new LmVm(scripts); vm.Expressions.Variables.Declare("selected", OperandType.Integer, VariableScope.Global, () => 0);
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu);
        vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "first\r\nsecond"); vm.SetProperty(menu.Name, PropertyType.PR_ONSELECT, "choice.lsb");
        var strategy = new TraceChoiceStrategy(TraceChoiceMode.Rotate); vm.Start("main.lsb");
        for (int now = 0; now < 10; now++) { vm.AutoInput(strategy); vm.Update(now); }
        Assert.Equal(1, strategy.Accepted); Assert.Equal(1, vm.Expressions.Variables.Resolve("selected")!.Value.AsInt());
        vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "new presentation"); vm.AutoInput(strategy); vm.Update(10);
        Assert.Equal(2, strategy.Accepted);
    }
    [Fact]
    public void AutomaticCenterButtonUsesPressReleaseAndNotify()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Wait("TRUE", 1000)));
        scripts.Add("notify.lsb", Script(Calc("clicked = TRUE")));
        using var vm = new LmVm(scripts); vm.Expressions.Variables.Declare("clicked", OperandType.Boolean, VariableScope.Global, () => false);
        var button = vm.Scene.Create("fullscreen", SceneObjectKind.Button);
        vm.SetProperty(button.Name, PropertyType.PR_WIDTH, 800); vm.SetProperty(button.Name, PropertyType.PR_HEIGHT, 600);
        vm.SetProperty(button.Name, PropertyType.PR_ONNOTIFY, "notify.lsb"); vm.Start("main.lsb");
        vm.AutoInput(); vm.Update(0); Assert.False(vm.Expressions.Variables.Resolve("clicked")!.Value.AsBool());
        vm.AutoInput(); vm.Update(16); Assert.True(vm.Expressions.Variables.Resolve("clicked")!.Value.AsBool());
        Assert.False(button.Control.Pressed); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void SampleBoundedExplorationCoversMoreThanTheLockedDoorLoop()
    {
        using var files = GameFileSystem.Open(TestResources.SampleGameDirectory);
        using var vm = LmVm.FromGame(files, new() { InstantText = true, CollectCoverage = true });
        var strategy = new TraceChoiceStrategy(TraceChoiceMode.Rotate);
        var locations = new HashSet<(string, int, int?)>(); long loops = 0;
        vm.Diagnostics.Trace += e => { if (e.Kind == "page") locations.Add((e.Location!.Script, e.Location.Instruction, e.Page)); if (e.Kind == "suspected-loop") loops++; };
        for (long now = 0; now < 600000 && vm.InstructionCount < 500000; now += 50)
        {
            vm.Input.KeysDown.Add(17); vm.AutoInput(strategy); vm.Update(now);
            if (vm.State is VmState.Faulted or VmState.Terminated) break;
        }
        Assert.Empty(vm.Diagnostics.Errors); Assert.Equal(0, loops);
        Assert.True(locations.Count > 12, $"Only {locations.Count} unique layout pages at {vm.Location}");
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, i => i.Kind is "cmd" or "func" or "event" or "audio");
    }
}
