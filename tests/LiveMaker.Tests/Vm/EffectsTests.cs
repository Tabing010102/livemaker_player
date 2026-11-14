using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class EffectsTests
{
    [Fact]
    public void OmittedMotionNamesKeepBothThumbnailAxesAliveUntilTheyReachFullSize()
    {
        var x = Motion("", PropertyType.PR_ZOOMX, 256, 400, 2);
        var y = Motion("", PropertyType.PR_ZOOMY, 256, 400, 2);
        x.Arguments["Name"] = new LiveParser(); y.Arguments["Name"] = new LiveParser();
        using var vm = Create(x, y, Wait("TRUE", 10000));
        vm.SetProperty("target", PropertyType.PR_ZOOMX, 1); vm.SetProperty("target", PropertyType.PR_ZOOMY, 1);
        vm.Update(0);
        Assert.Equal(2, vm.Scene.Objects.Count(o => o.PropertyMotion is { Anonymous: true }));
        foreach (long now in new long[] { 16, 216, 416, 432 }) vm.Update(now);
        Assert.DoesNotContain(vm.Scene.Objects, o => o.Kind == SceneObjectKind.PropMotion);
        Assert.Equal(256, vm.GetProperty("target", PropertyType.PR_ZOOMX).AsInt());
        Assert.Equal(256, vm.GetProperty("target", PropertyType.PR_ZOOMY).AsInt());
        Assert.Equal(1, vm.GetProperty("target", PropertyType.PR_FLOATZOOMX).AsFloat());
        Assert.Equal(1, vm.GetProperty("target", PropertyType.PR_FLOATZOOMY).AsFloat());
    }

    [Theory]
    [InlineData(0, 20.0)]
    [InlineData(1, 16.08174406815371)]
    [InlineData(2, 24.14213562373095)]
    public void MotionCapturesOnFirstUnpausedUpdateThenEvaluatesBeforeAdvancing(int kind, double middle)
    {
        using var vm = Create(Motion("m", PropertyType.PR_FLOATZOOMX, 30, 100, kind, true), Wait("Exists(\"m\")", 0), Calc("done = 1"));
        vm.Update(0); vm.SetProperty("target", PropertyType.PR_FLOATZOOMX, 5.0);
        vm.Update(2000); Assert.Equal(5, vm.GetProperty("target", PropertyType.PR_FLOATZOOMX).AsFloat());
        Assert.False(vm.GetProperty("m", PropertyType.PR_PLAYING).AsBool());
        vm.SetProperty("m", PropertyType.PR_PAUSED, false); vm.SetProperty("target", PropertyType.PR_FLOATZOOMX, 10.0);
        vm.Update(2050); Assert.Equal(10, vm.GetProperty("target", PropertyType.PR_FLOATZOOMX).AsFloat());
        vm.Update(2100); Assert.Equal(middle, vm.GetProperty("target", PropertyType.PR_FLOATZOOMX).AsFloat(), 10);
        vm.Update(2101); Assert.Equal(30, vm.GetProperty("target", PropertyType.PR_FLOATZOOMX).AsFloat());
        Assert.Null(vm.Scene.Find("m")); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("done").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    public void ZeroShortAndNegativeDurationKeepInitialValueForTheFirstUpdate(int duration)
    {
        using var vm = Create(Motion("", PropertyType.PR_ALPHA, 30, duration), Wait("TRUE", 10000));
        vm.Update(0); vm.Update(0); Assert.Equal(255, vm.GetProperty("target", PropertyType.PR_ALPHA).AsInt());
        vm.Update(1); Assert.Single(vm.Scene.Objects, o => o.Kind == SceneObjectKind.PropMotion);
        vm.Update(2); Assert.Equal(30, vm.GetProperty("target", PropertyType.PR_ALPHA).AsInt());
        Assert.DoesNotContain(vm.Scene.Objects, o => o.Kind == SceneObjectKind.PropMotion);
    }

    [Fact]
    public void MotionRetainsTargetIdentityAcrossRenameAndVisualNameCollisionUntilObjDel()
    {
        using var vm = Create(Motion("m", PropertyType.PR_LEFT, 100, 100), Wait("TRUE", 10000));
        vm.Update(0); vm.Update(10); vm.SetProperty("target", PropertyType.PR_NAME, "renamed"); vm.Update(20);
        Assert.Equal(10, vm.GetProperty("renamed", PropertyType.PR_LEFT).AsInt());
        vm.Scene.Create("renamed", SceneObjectKind.Box); vm.Update(30);
        Assert.NotNull(vm.Scene.Find("m")); Assert.Equal(0, vm.GetProperty("renamed", PropertyType.PR_LEFT).AsInt());
        Assert.Equal(20, vm.GetProperty("renamed_2", PropertyType.PR_LEFT).AsInt());
        vm.Scene.Delete("renamed_2"); vm.Update(40); Assert.Null(vm.Scene.Find("m"));
        using var cancel = Create(Motion("m", PropertyType.PR_LEFT, 100, 100), Wait("TRUE", 10000));
        cancel.Update(0); cancel.Update(10); cancel.Scene.Delete("m"); cancel.Update(1000);
        Assert.Equal(0, cancel.GetProperty("target", PropertyType.PR_LEFT).AsInt());
    }

    [Fact]
    public void SimultaneousMotionsUseCreationOrderAndPausedClockDoesNotCatchUp()
    {
        using var vm = Create(Motion("a", PropertyType.PR_LEFT, 100, 100), Motion("b", PropertyType.PR_LEFT, 200, 100), Wait("TRUE", 10000));
        vm.Update(0); vm.Update(25); vm.Update(50); Assert.Equal(50, vm.GetProperty("target", PropertyType.PR_LEFT).AsInt());
        vm.SetProperty("a", PropertyType.PR_PAUSED, true); vm.SetProperty("b", PropertyType.PR_PAUSED, true); vm.Update(5000);
        vm.SetProperty("b", PropertyType.PR_PAUSED, false); vm.Update(5025); Assert.Equal(100, vm.GetProperty("target", PropertyType.PR_LEFT).AsInt());
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(-5, -1)]
    public void IntegerMotionPropertiesTruncateRatherThanRound(int value, int expected)
    {
        using var vm = Create(Motion("m", PropertyType.PR_LEFT, value, 100), Wait("TRUE", 10000));
        vm.Update(0); vm.Update(39); vm.Update(40); Assert.Equal(expected, vm.GetProperty("target", PropertyType.PR_LEFT).AsInt());
    }

    [Fact]
    public void SaveRestoresMotionInitialValueElapsedTargetAndWaitingContinuation()
    {
        string root = TestArtifacts.DirectoryFor("effects-save/" + Guid.NewGuid().ToString("N")), game = Path.Combine(root, "game"), save = Path.Combine(root, "saves");
        Directory.CreateDirectory(game);
        var scripts = Scripts(Motion("m", PropertyType.PR_LEFT, 100, 200, 2), Wait("Exists(\"m\")", 0), Calc("done = 1"), Wait("TRUE", 10000));
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        using var original = new LmVm(scripts) { Files = files }; original.AttachSaves(new(new(), save, game));
        original.Scene.Create("target", SceneObjectKind.Box); original.Start("main.lsb"); original.Update(0); original.Update(35); original.Update(70);
        Assert.True(original.SaveGame(0, "motion"));
        using var otherFiles = GameFileSystem.Open(game, saveDirectory: save);
        using var restored = new LmVm(scripts) { Files = otherFiles }; restored.AttachSaves(new(new(), save, game));
        Assert.True(restored.LoadGame(0)); Assert.Equal(original.GetSaveFingerprint(), restored.GetSaveFingerprint());
        foreach (long elapsed in new long[] { 16, 57, 150, 151 })
        {
            original.Update(70 + elapsed); restored.Update(elapsed);
            Assert.Equal(original.GetSaveFingerprint(), restored.GetSaveFingerprint());
        }
        Assert.Equal(1, restored.Expressions.Evaluator.Evaluate("done").AsInt()); Assert.Empty(restored.Diagnostics.Errors);
    }

    [Fact]
    public void FlipPreservesParametersAndSurfaceDeletionDuringItsWait()
    {
        var flip = Command(CommandType.Flip, ("Wipe", ExpressionParser.Parse("20")), ("Time", ExpressionParser.Parse("800")),
            ("Reverse", ExpressionParser.Parse("TRUE")), ("Act", ExpressionParser.Parse("1")), ("Targets", new List<LiveParser>()),
            ("Delete", ExpressionParser.Parse("TRUE")), ("Param", new List<LiveParser> { ExpressionParser.Parse("12"), ExpressionParser.Parse("3") }),
            ("Source", ExpressionParser.Parse("\"mask.gal\"")), ("DifferenceOnly", ExpressionParser.Parse("TRUE")));
        using var vm = Create(flip, Calc("done = 1")); vm.Scene.Create("incoming", SceneObjectKind.Box, SceneGraph.BackSurface);
        vm.Update(0); Assert.Null(vm.Scene.Find("target")); Assert.True(vm.Scene.InPrimary(vm.Scene.Find("incoming")!));
        Assert.Equal(12, vm.Flip!.Parameter0); Assert.Equal(3, vm.Flip.Parameter1); Assert.Equal("mask.gal", vm.Flip.Source);
        Assert.True(vm.Flip.Reverse); Assert.True(vm.Flip.DifferenceOnly);
        vm.Update(799); Assert.Equal(0, vm.Expressions.Evaluator.Evaluate("done").AsInt());
        vm.Update(800); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("done").AsInt()); Assert.Empty(vm.Diagnostics.Unimplemented);
    }

    [Fact]
    public void MissingImageReplacesOldMetadataAndPixelsAndKeepsTheRequestInstruction()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        using var stream = new MemoryStream(); StandardImageCodec.WritePng(new RgbaImage(20, 30, new byte[20 * 30 * 4]), stream);
        files.WriteAllBytes("mem:old.png", stream.ToArray());
        using var vm = Create(Wait("TRUE", 10000)); vm.Files = files; vm.Update(0);
        var location = vm.Location; var trace = new List<VmTraceEntry>(); vm.Diagnostics.Trace += trace.Add;
        vm.SetProperty("target", PropertyType.PR_SOURCE, "mem:old.png"); Assert.Equal(20, vm.GetProperty("target", PropertyType.PR_WIDTH).AsInt());
        vm.SetProperty("target", PropertyType.PR_INDEX, 12); vm.SetProperty("target", PropertyType.PR_SOURCE, "missing.gal");
        Assert.Equal(8, vm.GetProperty("target", PropertyType.PR_WIDTH).AsInt()); Assert.Equal(8, vm.GetProperty("target", PropertyType.PR_ORIGHEIGHT).AsInt());
        Assert.Equal(1, vm.GetProperty("target", PropertyType.PR_COUNT).AsInt()); Assert.Equal(0, vm.GetProperty("target", PropertyType.PR_INDEX).AsInt());
        var diagnostic = Assert.Single(trace, e => e.Kind == "unimpl:resource"); Assert.Equal(location, diagnostic.Location); Assert.Equal("missing.gal", diagnostic.Detail);
        var media = new GameMediaCache(files, new LiveMaker.Core.Text.LmEncoding().GameEncoding);
        var placeholder = media.Image("missing.gal")!; Assert.Equal(8, placeholder.Width); Assert.All(placeholder.Pixels, b => Assert.Equal(0, b));
        Assert.False(files.Exists("missing.gal")); Assert.Throws<FileNotFoundException>(() => files.ReadAllBytes("missing.gal"));
    }

    [Fact]
    public void BrightnessDefaultsAndClampsAtEverySetterIncludingMotion()
    {
        using var vm = Create(Motion("m", PropertyType.PR_BRIGHTNESS, -100, 1), Wait("TRUE", 10000));
        Assert.Equal(255, vm.GetProperty("target", PropertyType.PR_BRIGHTNESS).AsInt());
        vm.SetProperty("target", PropertyType.PR_BRIGHTNESS, 999); Assert.Equal(255, vm.GetProperty("target", PropertyType.PR_BRIGHTNESS).AsInt());
        vm.Scene.Find("target")!.Set(PropertyType.PR_BRIGHTNESS, -1); Assert.Equal(0, vm.GetProperty("target", PropertyType.PR_BRIGHTNESS).AsInt());
        vm.SetProperty("target", PropertyType.PR_BRIGHTNESS, 255); vm.Update(0); vm.Update(1); vm.Update(2);
        Assert.Equal(0, vm.GetProperty("target", PropertyType.PR_BRIGHTNESS).AsInt());
    }

    [Fact]
    public void ReportedSamplePathsAreAbsentFromBothOriginalArchiveAndLooseFiles()
    {
        using var files = GameFileSystem.Open(TestResources.SampleGameDirectory);
        string[] missing = ["グラフィック\\キャラ\\コマンド\\0.gal", "runimage\\グラフィック\\キャラ\\ダミー.gal", "グラフィック\\キャラ\\立ち\\表情\\立ち【顔色】ダミー.gal"];
        foreach (string path in missing)
        {
            Assert.False(files.Exists(path)); Assert.False(File.Exists(Path.Combine(files.GameDirectory, path)));
            Assert.DoesNotContain(files.Archive!.Entries, e => e.Name.Equals(path, StringComparison.OrdinalIgnoreCase));
        }
        Assert.True(files.Exists("グラフィック\\キャラ\\コマンド\\00.gal"));
        Assert.True(files.Exists("グラフィック\\キャラ\\ダミー.gal"));
    }

    private static MemoryScriptSource Scripts(params LsbCommand[] commands)
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script([Variable("done", OperandType.Integer, VariableScope.Global, "0"), .. commands])); return source;
    }
    private static LmVm Create(params LsbCommand[] commands)
    {
        var vm = new LmVm(Scripts(commands)); vm.Scene.Create("target", SceneObjectKind.Box); vm.Start("main.lsb"); return vm;
    }
    internal static LsbCommand Motion(string name, PropertyType property, int value, int duration, int kind = 0, bool paused = false)
        => Command(CommandType.PropMotion, ("Name", ExpressionParser.Parse('"' + name + '"')), ("ObjName", ExpressionParser.Parse("\"target\"")),
            ("ObjProp", ExpressionParser.Parse(property.ToString())), ("Value", ExpressionParser.Parse(value.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            ("Time", ExpressionParser.Parse(duration.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            ("MoveType", ExpressionParser.Parse(kind.ToString(System.Globalization.CultureInfo.InvariantCulture))), ("Paused", ExpressionParser.Parse(paused ? "TRUE" : "FALSE")));
}
