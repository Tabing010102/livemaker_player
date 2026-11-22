using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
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
    public void NativeOnlyPreviewRestoresCallbacksInputFlagsAndPerItemState()
    {
        var game = SaveIntegrationTests.Scratch();
        File.WriteAllText(Path.Combine(game, "menu.lpm"), """
            <?xml version="1.0" encoding="utf-8"?>
            <PrevMenu><Button><Item><Name>start</Name></Item><Item><Name>disabled</Name><Group>-1</Group></Item><Item><Name>hidden</Name></Item></Button></PrevMenu>
            """);
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 1000)));
        source.Add("select.lsb", Script(Calc("selected=selected+1")));
        source.Add("end.lsb", Script(Calc("completed=completed+1")));
        using var files = GameFileSystem.Open(game);
        using var original = new LmVm(source) { Files = files };
        original.Expressions.Variables.Declare("selected", OperandType.Integer, VariableScope.Global, () => 0);
        original.Expressions.Variables.Declare("completed", OperandType.Integer, VariableScope.Global, () => 0);
        original.Scene.Create("menu", SceneObjectKind.PreviewMenu);
        original.SetProperty("menu", PropertyType.PR_SOURCE, "menu.lpm");
        original.SetProperty("menu", PropertyType.PR_ONSELECT, "select.lsb");
        original.SetProperty("menu", PropertyType.PR_ONPLAYEND, "end.lsb");
        original.SetProperty("menu", PropertyType.PR_ONKEYDOWN, "key.lsb");
        original.SetProperty("menu", PropertyType.PR_ONWHEELUP, "wheel.lsb");
        original.SetProperty("menu", PropertyType.PR_HANDLEKEY, true);
        original.SetProperty("menu", PropertyType.PR_IGNOREMOUSE, 2);
        var menu = original.Scene.Find("menu")!;
        menu.MenuItems[1].Enabled = false; menu.MenuItems[1].Selected = true; menu.MenuItems[2].Visible = false;
        original.Start("main.lsb"); original.Update(0);
        var store = new VmSaveStore(new()); store.File.Entries.Add(new() { Name = "GAMESAVEDATA0", Record = original.CaptureGame("native-only") });
        using var restored = new LmVm(source) { Files = files }; restored.AttachSaves(store); restored.LoadGame(0);
        var loaded = restored.Scene.Find("menu")!;
        Assert.False(loaded.MenuItems[1].Enabled); Assert.True(loaded.MenuItems[1].Selected); Assert.False(loaded.MenuItems[2].Visible);
        Assert.Equal("key.lsb", loaded.Get(PropertyType.PR_ONKEYDOWN).AsString());
        Assert.Equal("wheel.lsb", loaded.Get(PropertyType.PR_ONWHEELUP).AsString());
        Assert.True(loaded.Get(PropertyType.PR_HANDLEKEY).AsBool()); Assert.Equal(2, loaded.Get(PropertyType.PR_IGNOREMOUSE).AsInt());
        Assert.True(restored.ActivateMenuItem("menu", 0)); restored.Update(1); restored.Update(2);
        Assert.Equal(1, restored.Expressions.Evaluator.Evaluate("selected").AsInt());
        Assert.Equal(1, restored.Expressions.Evaluator.Evaluate("completed").AsInt());
        Assert.Empty(restored.Diagnostics.Errors);
    }

    [Theory]
    [InlineData(SceneObjectKind.Edit, false)]
    [InlineData(SceneObjectKind.Memo, false)]
    [InlineData(SceneObjectKind.Memo, true)]
    public void NativeTextInputKeepsFocusWithAZeroStoredHandleKey(SceneObjectKind kind, bool readOnly)
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 0)));
        var game = SaveDataCodec.CreateGame(); var scene = game.Record("Scene"); var input = SaveDataCodec.CreateComponent((byte)kind);
        input["Name"].Value = Str("input"); input["Text"].Value = Str("abc"); input["Native_030"].Value = (byte)1;
        input["Native_28C"].Value = (byte)(readOnly ? 1 : 0);
        var paused = SaveDataCodec.CreateComponent((byte)kind); paused["Name"].Value = Str("paused");
        paused["Native_030"].Value = (byte)1; paused["Native_3DC"].Value = (byte)1;
        scene.Record("Base0").Records("Children").AddRange([input, paused]);
        scene["FocusedComponent"].Value = Str("input"); game["AfterLoadScript"].Value = Str("main.lsb");
        Assert.Equal(0, input.Get<byte>("Native_0A1"));
        var store = new VmSaveStore(new()); store.File.Entries.Add(new() { Name = "GAMESAVEDATA36", Data = SaveDataCodec.Write(game) });
        using var vm = new LmVm(source); vm.AttachSaves(store); Assert.True(vm.LoadGame(36)); vm.Update(16);
        Assert.False(vm.FocusControl("paused"));
        var focused = Assert.IsType<SceneObject>(vm.FocusedControl); Assert.Equal("input", focused.Name); Assert.Equal(0, focused.Control.Edit.Caret);
        vm.CommitEditText("X"); Assert.Equal(readOnly ? "abc" : "Xabc", vm.GetProperty("input", PropertyType.PR_TEXT).AsString());
        var written = vm.CaptureGame().Record("Scene").Record("Base0").Records("Children").Single(r => r.Text("Name") == "input");
        Assert.Equal(0, written.Get<byte>("Native_0A1"));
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
