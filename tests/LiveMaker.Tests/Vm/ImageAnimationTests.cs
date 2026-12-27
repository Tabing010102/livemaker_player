using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class ImageAnimationTests
{
    private static (GameFileSystem Files, MemoryScriptSource Scripts) Fixture()
    {
        var files = GameFileSystem.Open(TestResources.FixturePath("evt10"));
        files.WriteAllBytes("mem:anim.gal", File.ReadAllBytes(TestResources.FixturePath("evt10", "anim.gal")));
        return (files, new MemoryScriptSource());
    }

    [Fact]
    public void NonRepeatingGalImageAdvancesByFrameDelaysAndRaisesEndOnce()
    {
        var fixture = Fixture(); using var files = fixture.Files;
        fixture.Scripts.Add("main.lsb", Script(CinemaIntegrationTests.New(CommandType.ImgNew, "image", "mem:anim.gal",
            (PropertyType.PR_REPEAT, "FALSE"), (PropertyType.PR_AUTOSCRAP, "FALSE"), (PropertyType.PR_ONPLAYEND, "\"end.lsb\"")),
            Wait("GetProp(\"image\", PR_PLAYING)", 0), Wait("TRUE", 1000)));
        fixture.Scripts.Add("end.lsb", Script(Calc("ended = ended + 1")));
        using var vm = new LmVm(fixture.Scripts) { Files = files };
        vm.Expressions.Variables.Declare("ended", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Start("main.lsb"); vm.Update(0);
        Assert.True(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
        vm.Update(66); Assert.Equal(0, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        vm.Update(67); Assert.Equal(1, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        vm.Update(299); Assert.True(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
        vm.Update(300); Assert.Equal(2, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.True(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
        vm.Update(367); Assert.False(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
        vm.Update(368); vm.Update(500);
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("ended").AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void RepeatingGalImageUsesDelayBeforeLoopAndPauseFreezesIt()
    {
        var fixture = Fixture(); using var files = fixture.Files;
        fixture.Scripts.Add("main.lsb", Script(CinemaIntegrationTests.New(CommandType.ImgNew, "image", "mem:anim.gal",
            (PropertyType.PR_REPEAT, "TRUE")), Wait("TRUE", 1000)));
        using var vm = new LmVm(fixture.Scripts) { Files = files };
        vm.Start("main.lsb"); vm.Update(0); vm.SetProperty("image", PropertyType.PR_DELAY, 100);
        vm.Update(367); Assert.Equal(2, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.True(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
        vm.SetProperty("image", PropertyType.PR_ANIPAUSED, true); vm.Update(500);
        Assert.Equal(2, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.False(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
        vm.SetProperty("image", PropertyType.PR_ANIPAUSED, false); vm.Update(600);
        Assert.Equal(0, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        vm.SetProperty("image", PropertyType.PR_INDEX, 1); Assert.Equal(1, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void AutoScrapRemovesImageAndMediaPlayRestartsAnImage()
    {
        var fixture = Fixture(); using var files = fixture.Files;
        fixture.Scripts.Add("main.lsb", Script(CinemaIntegrationTests.New(CommandType.ImgNew, "image", "mem:anim.gal",
            (PropertyType.PR_AUTOSCRAP, "TRUE")), Wait("TRUE", 1000)));
        fixture.Scripts.Add("replay.lsb", Script(Command(CommandType.MediaPlay, ("Target", LiveMaker.Core.Expressions.ExpressionParser.Parse("\"image\""))), Wait("TRUE", 1000)));
        using var vm = new LmVm(fixture.Scripts) { Files = files };
        vm.Start("main.lsb"); vm.Update(0); vm.Update(367); Assert.Null(vm.Scene.Find("image"));

        vm.Start("main.lsb"); vm.Update(1000); vm.SetProperty("image", PropertyType.PR_INDEX, 2);
        vm.Start("replay.lsb"); vm.Update(1000); Assert.Equal(0, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.True(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
    }

    [Fact]
    public void PauseAndCabinetSuspendTheImageClockWithoutChangingItsFrame()
    {
        var fixture = Fixture(); using var files = fixture.Files;
        fixture.Scripts.Add("main.lsb", Script(CinemaIntegrationTests.New(CommandType.ImgNew, "image", "mem:anim.gal",
            (PropertyType.PR_REPEAT, "TRUE")), Wait("TRUE", 1000)));
        using var vm = new LmVm(fixture.Scripts) { Files = files };
        vm.Start("main.lsb"); vm.Update(0); vm.Update(100);
        Assert.Equal(1, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        vm.SetProperty("image", PropertyType.PR_PAUSED, true); vm.Update(500);
        Assert.Equal(1, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.False(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
        vm.SetProperty("image", PropertyType.PR_PAUSED, false);
        vm.Scene.Create("cabinet", SceneObjectKind.Cabinet, SceneGraph.BackSurface);
        vm.Scene.Reparent(vm.Scene.Find("image")!, "cabinet"); vm.Update(600);
        Assert.Equal(1, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.False(vm.GetProperty("image", PropertyType.PR_PLAYING).AsBool());
        vm.Scene.Reparent(vm.Scene.Find("image")!, ""); vm.Update(601);
        Assert.Equal(1, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void RepeatDelayExpressionIsEvaluatedAtEachLoopBoundary()
    {
        var fixture = Fixture(); using var files = fixture.Files;
        fixture.Scripts.Add("main.lsb", Script(Variable("delay", OperandType.Integer, VariableScope.Global, "100"),
            CinemaIntegrationTests.New(CommandType.ImgNew, "image", "mem:anim.gal", (PropertyType.PR_REPEAT, "TRUE"),
                (PropertyType.PR_DELAY, "delay")), Wait("TRUE", 1000)));
        using var vm = new LmVm(fixture.Scripts) { Files = files };
        vm.Start("main.lsb"); vm.Update(0);
        vm.Update(367); Assert.Equal(2, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        vm.Update(466); Assert.Equal(2, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        vm.Update(467); Assert.Equal(0, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        vm.Expressions.Evaluator.Evaluate("delay = 0");
        vm.Update(834); Assert.Equal(0, vm.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void TileAndMapImageDoNotUseOrdinaryImageAnimationState()
    {
        var fixture = Fixture(); using var files = fixture.Files;
        fixture.Scripts.Add("main.lsb", Script(
            CinemaIntegrationTests.New(CommandType.TileNew, "tile", "mem:anim.gal"),
            CinemaIntegrationTests.New(CommandType.MapImgNew, "map", "mem:anim.gal"), Wait("TRUE", 1000)));
        using var vm = new LmVm(fixture.Scripts) { Files = files };
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1000);
        Assert.False(vm.GetProperty("tile", PropertyType.PR_PLAYING).AsBool());
        Assert.False(vm.GetProperty("map", PropertyType.PR_PLAYING).AsBool());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void SaveAndSessionRestoreKeepImageAnimationProgressAndDelayParser()
    {
        var game = SaveIntegrationTests.Scratch();
        File.Copy(TestResources.FixturePath("evt10", "anim.gal"), Path.Combine(game, "anim.gal"));
        var scripts = new MemoryScriptSource();
        scripts.Add("main.lsb", Script(Variable("delay", OperandType.Integer, VariableScope.Global, "25"),
            CinemaIntegrationTests.New(CommandType.ImgNew, "image", "anim.gal", (PropertyType.PR_REPEAT, "TRUE"),
                (PropertyType.PR_DELAY, "delay")), Wait("TRUE", 1000)));
        using var files = GameFileSystem.Open(game, saveDirectory: SaveIntegrationTests.Scratch());
        using var live = new LmVm(scripts) { Files = files };
        live.Start("main.lsb"); live.Update(0); live.Update(100);
        Assert.Equal(1, live.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        live.SaveGame(0, "animation"); live.Update(100); live.Update(300);
        Assert.Equal(2, live.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        Assert.True(live.LoadGame(0)); live.Update(301);
        Assert.Equal(1, live.GetProperty("image", PropertyType.PR_INDEX).AsInt());
        live.Update(500); Assert.Equal(2, live.GetProperty("image", PropertyType.PR_INDEX).AsInt());

        using var otherFiles = GameFileSystem.Open(game);
        using var restored = new LmVm(scripts) { Files = otherFiles };
        live.Update(550); var frozen = live.CaptureSession(); var bytes = frozen.Encode();
        restored.RestoreSession(bytes.Native, bytes.Extra, frozen.Runtime, frozen.Memory);
        Assert.Equal(live.GetProperty("image", PropertyType.PR_INDEX), restored.GetProperty("image", PropertyType.PR_INDEX));
        restored.Update(567); live.Update(567);
        Assert.Equal(live.GetProperty("image", PropertyType.PR_INDEX), restored.GetProperty("image", PropertyType.PR_INDEX));
        Assert.Empty(live.Diagnostics.Errors); Assert.Empty(restored.Diagnostics.Errors);
    }
}
