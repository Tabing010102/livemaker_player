using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.Cinema;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class VisualComponentTests
{
    [Theory]
    [InlineData(ParticleMotion.Snow, 1.5, 2, 4, 0)]
    [InlineData(ParticleMotion.Star, 10, 1.05, 2, 100)]
    [InlineData(ParticleMotion.Fluff, .01, -1, 1, 200)]
    [InlineData(ParticleMotion.Twister, 1, 50, .1, 200)]
    public void ParticlesAreFramePartitionIndependentAndRestoreExactly(ParticleMotion mode, double a, double b, double c, int y)
    {
        var p = new ParticleParameters(320, 240, mode, a, b, c);
        var one = new ParticleSimulation(123); var many = new ParticleSimulation(123);
        ParticleEmission Emit() => new(20, 160, y);
        one.Advance(1000, p, Emit);
        for (int ms = 0; ms <= 1000; ms += 10) many.Advance(ms, p, Emit);
        Assert.Equal(one.Capture().Particles, many.Capture().Particles);
        Assert.Equal(one.Particles.Select(s => one.Pose(s)), many.Particles.Select(s => many.Pose(s)));
        var restored = new ParticleSimulation(0); restored.Restore(one.Capture());
        one.Advance(1400, p, Emit); restored.Advance(1400, p, Emit);
        Assert.Equal(one.Capture().Particles, restored.Capture().Particles);
        Assert.Equal(one.Capture().RandomState, restored.Capture().RandomState);
    }
    [Fact]
    public void DurationDrainsLiveParticlesAndNoneStopsEmissionWithoutDeletingThem()
    {
        var p = new ParticleParameters(100, 100, ParticleMotion.Snow, 2, 1, 0, DurationMs: 100);
        var s = new ParticleSimulation(1); s.Advance(100, p, () => new(20, 50, 0));
        Assert.Equal(5, s.Particles.Count); Assert.False(s.Drained(p));
        s.Advance(200, p with { Motion = ParticleMotion.None }, () => throw new InvalidOperationException());
        Assert.Equal(5, s.Particles.Count);
        s.Advance(2000, p, () => throw new InvalidOperationException()); Assert.True(s.Drained(p));
    }
    [Fact]
    public void DelphiRandomAndFireFixedTicksAreStableAcrossSaveAndHostSteps()
    {
        uint seed = 0; Assert.Equal(1u, EffectRandom.Next(ref seed)); Assert.Equal(134775814u, EffectRandom.Next(ref seed));
        var one = new FireSimulation(123); var many = new FireSimulation(123);
        one.Advance(1000, 96, 128, 80);
        for (int ms = 0; ms <= 1000; ms += 10) many.Advance(ms, 96, 128, 80);
        Assert.Equal(one.Image!.Pixels, many.Image!.Pixels); Assert.Contains(one.Image.Pixels, v => v > 20);
        var image = one.Image; one.Advance(1001, 96, 128, 80); Assert.Same(image, one.Image);
        var restored = new FireSimulation(0); restored.Restore(one.Capture());
        restored.Advance(1800, 96, 128, 80); one.Advance(1800, 96, 128, 80);
        Assert.Equal(one.Image.Pixels, restored.Image!.Pixels);
    }
    [Fact]
    public void CommandsKeepNativeKindsAndReevaluateEmitterExpressions()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(
            Variable("emits", OperandType.Integer, VariableScope.Global, "0"),
            Object(CommandType.ParticleNew, "p", (PropertyType.PR_WIDTH, "200"), (PropertyType.PR_HEIGHT, "250"),
                (PropertyType.PR_PARTMOTION, "PM_SNOW"), (PropertyType.PR_PARAM, "1.5"), (PropertyType.PR_DELAY, "20"),
                (PropertyType.PR_APPEARX, "emits = emits + 1")),
            Object(CommandType.FireNew, "f"), Object(CommandType.MemoNew, "m"), Object(CommandType.MapImgNew, "map"), Object(CommandType.WaveNew, "w"), Wait("TRUE", 10000)));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0); vm.Update(100);
        Assert.Empty(vm.Diagnostics.Unimplemented); Assert.Empty(vm.Diagnostics.Errors);
        Assert.Equal(new[] { 14, 6, 11, 18, 19 }, new[] { "p", "f", "m", "map", "w" }.Select(n => vm.GetProperty(n, PropertyType.PR_COMPOTYPE).AsInt()));
        Assert.Equal(6, vm.Expressions.Evaluator.Evaluate("emits").AsInt());
        Assert.Equal(new double[] { 1, 2, 3, 4, 5, 6 }, vm.Scene.Find("p")!.Visual!.Particles!.Particles.Select(s => s.OriginX));
        vm.SetProperty("p", PropertyType.PR_ANIPAUSED, true); vm.Update(500); Assert.Equal(100, vm.Scene.Find("p")!.Visual!.ElapsedMs);
        Assert.Equal(0, vm.GetProperty("p", PropertyType.PR_INDEX).AsInt());
        vm.SetProperty("p", PropertyType.PR_ANIPAUSED, false); vm.Update(520); Assert.Equal(7, vm.Expressions.Evaluator.Evaluate("emits").AsInt());
    }
    [Fact]
    public void ParticleIndexIsStoredPrewarmRatherThanAnElapsedClock()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Object(CommandType.ParticleNew, "p",
            (PropertyType.PR_PARTMOTION, "PM_SNOW"), (PropertyType.PR_HEIGHT, "250"), (PropertyType.PR_DELAY, "20"), (PropertyType.PR_INDEX, "100")), Wait("TRUE", 10000)));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        Assert.Equal(6, vm.Scene.Find("p")!.Visual!.Particles!.Particles.Count);
        Assert.Equal(100, vm.GetProperty("p", PropertyType.PR_INDEX).AsInt());
        vm.SetProperty("p", PropertyType.PR_INDEX, 900); vm.Update(20);
        Assert.Equal(7, vm.Scene.Find("p")!.Visual!.Particles!.Particles.Count);
        Assert.Equal(120, vm.Scene.Find("p")!.Visual!.ElapsedMs); Assert.Equal(900, vm.GetProperty("p", PropertyType.PR_INDEX).AsInt());
    }
    [Fact]
    public void FreshVmResumesParticlesFireWaveAndTrailWithTheSameFingerprint()
    {
        string root = TestArtifacts.DirectoryFor("visual-save/" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "game"), saves = Path.Combine(root, "saves"); Directory.CreateDirectory(game);
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(
            Object(CommandType.ParticleNew, "p", (PropertyType.PR_PARTMOTION, "1"), (PropertyType.PR_DELAY, "20"), (PropertyType.PR_HEIGHT, "250"),
                (PropertyType.PR_APPEARX, "Random(200)"), (PropertyType.PR_PARAM, "1.5")),
            Object(CommandType.FireNew, "f", (PropertyType.PR_ORIGWIDTH, "32"), (PropertyType.PR_ORIGHEIGHT, "48")),
            Object(CommandType.WaveNew, "w"), Object(CommandType.ImgNew, "trail", (PropertyType.PR_BLURSPAN, "8"), (PropertyType.PR_BLURDELAY, "100")), Wait("TRUE", 10000)));
        using var files = GameFileSystem.Open(game, saveDirectory: saves);
        using var original = new LmVm(source) { Files = files }; original.AttachSaves(new(new(), saves, game)); original.Start("main.lsb");
        original.Update(0); original.Update(250); original.SetProperty("trail", PropertyType.PR_LEFT, 40); original.Update(300);
        Assert.True(original.SaveGame(0, "visual")); string fingerprint = original.GetSaveFingerprint();
        using var restoredFiles = GameFileSystem.Open(game, saveDirectory: saves);
        using var restored = new LmVm(source) { Files = restoredFiles }; restored.AttachSaves(new(new(), saves, game));
        Assert.True(restored.LoadGame(0)); Assert.Equal(fingerprint, restored.GetSaveFingerprint());
        foreach (int dt in new[] { 17, 50, 100, 600 })
        {
            original.Update(300 + dt); restored.Update(dt);
            Assert.Equal(original.GetSaveFingerprint(), restored.GetSaveFingerprint());
            Assert.Equal(original.Scene.Find("f")!.Visual!.Fire!.Image!.Pixels, restored.Scene.Find("f")!.Visual!.Fire!.Image!.Pixels);
        }
    }
    [Fact]
    public void MemoRetainsNewlinesAndHonorsReadOnlyWhileMapUsesWindingAndInclusiveRectangles()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 10000)));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        var memo = vm.Scene.Create("memo", SceneObjectKind.Memo); vm.FocusControl("memo");
        vm.CommitEditText("第一行\nsecond😀"); Assert.Equal("第一行\r\nsecond😀", memo.Get(PropertyType.PR_TEXT).AsString());
        vm.Input.KeysClicked.Add(13); vm.Update(1); Assert.EndsWith("\r\n", memo.Get(PropertyType.PR_TEXT).AsString(), StringComparison.Ordinal);
        vm.SetProperty("memo", PropertyType.PR_READONLY, true); vm.CommitEditText("ignored");
        Assert.DoesNotContain("ignored", memo.Get(PropertyType.PR_TEXT).AsString(), StringComparison.Ordinal);
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(3);
        foreach (byte shape in new byte[] { 0, 1, 2 })
        {
            writer.Write(1); writer.Write((byte)('A' + shape)); writer.Write(shape);
            if (shape == 2) { writer.Write(3); foreach (int n in new[] { 0, 0, 10, 0, 5, 10 }) writer.Write(n); }
            else foreach (int n in new[] { 0, 0, 10, 10 }) writer.Write(n);
        }
        var map = ImageMap.Read(stream.ToArray(), Encoding.UTF8);
        Assert.True(map.Regions[0].Contains(10, 10)); Assert.False(map.Regions[0].Contains(11, 10));
        Assert.True(map.Regions[1].Contains(5, 5)); Assert.False(map.Regions[1].Contains(0, 0));
        Assert.True(map.Regions[2].Contains(5, 5)); Assert.False(map.Regions[2].Contains(0, 8));
    }
    [Fact]
    public void CinemaNonRepeatingMotionParticlesExpireWhenTheirSourceEnds()
    {
        var timeline = new CinemaTimeline(CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Particle("short.lmt"), 120)));
        var simulation = new CinemaEffects(321);
        simulation.Evaluate(timeline, 60, source => { Assert.Equal("short.lmt", source); return 50; });
        var particles = simulation.Get(0)!.Particles!;
        Assert.Equal(3, particles.Particles.Count);
        Assert.All(particles.Particles, p => Assert.InRange(particles.Pose(p).AgeMs, 0, 49));
    }
    [Fact]
    public void CinemaFireAndTrailsAreEvaluatedAndResumeFromSavedSimulation()
    {
        var transform = CinemaFixture.Transform with { Position = new(new(0, 0), new(100, 0)), ExtraPosition = new(new(16, 100), new(16, 100)) };
        var timeline = new CinemaTimeline(CinemaFixture.Document(new(CinemaFixture.Fire(), 120), new(CinemaFixture.Image(transform), 120)));
        var snapshot = timeline.EvaluateFrame(30); var image = snapshot.Elements[1];
        Assert.NotEmpty(image.Trail); Assert.All(image.Trail, e => Assert.True(e.Pose.Position.X < image.Pose.Position.X));
        Assert.All(image.Trail, e => Assert.InRange(e.Pose.Blend.NativeAlpha, 0, 127));
        var simulation = new CinemaEffects(321); simulation.Evaluate(timeline, 30);
        var saved = simulation.Capture(); var restored = new CinemaEffects(saved.Seed); restored.Restore(saved);
        simulation.Evaluate(timeline, 60); restored.Evaluate(timeline, 60);
        Assert.Equal(simulation.Get(0)!.Fire!.Image!.Pixels, restored.Get(0)!.Fire!.Image!.Pixels);
    }
    internal static LsbCommand Object(CommandType type, string name, params (PropertyType Property, string Expression)[] properties)
    {
        var command = Command(type); command.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse('"' + name + '"')));
        foreach (var (property, expression) in properties) command.Components.Add(new(property, ExpressionParser.Parse(expression)));
        return command;
    }
}
