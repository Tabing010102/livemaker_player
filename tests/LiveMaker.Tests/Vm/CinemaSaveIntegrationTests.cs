using System.Buffers.Binary;
using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.Cinema;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class CinemaSaveIntegrationTests
{
    [Theory]
    [InlineData(50, false, false)]
    [InlineData(150, false, false)]
    [InlineData(250, true, false)]
    [InlineData(50, false, true)]
    public void NewVmRestoresCinemaMotionAndPreviewWithoutReplayingCompletion(int checkpoint, bool repeat, bool cabinet)
    {
        string root = TestArtifacts.DirectoryFor("save-cinema/" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "game"), save = Path.Combine(root, "saves"); Directory.CreateDirectory(game);
        File.WriteAllBytes(Path.Combine(game, "movie.lcm"), CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Box(), 60),
            new CinemaFixture.Track(new CinemaSound("tone.wav", new(1000, 500), new(0, 0), 0, 0), 60)).OriginalBytes.ToArray());
        File.WriteAllBytes(Path.Combine(game, "motion.lmt"), CinemaFixture.Document(111, true, 2, new(2, 3), true,
            new CinemaFixture.Track(new CinemaText("test", 0, "", 20, 0, 0, 0xffffff, 1,
                CinemaFixture.Transform with { Position = new(new(2, 3), new(12, 13)) }), 6)).OriginalBytes.ToArray());
        File.WriteAllText(Path.Combine(game, "menu.lpm"), """
            <?xml version="1.0" encoding="utf-8"?><PrevMenu><Version>106</Version><Width>32</Width><Height>24</Height>
            <Button><Item><Name>start</Name><SettleImagePath>motion.lmt</SettleImagePath></Item></Button></PrevMenu>
            """, Encoding.UTF8);
        byte[] wave = new byte[44 + 8000]; "RIFF"u8.CopyTo(wave); "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16); BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), 8000);
        "data"u8.CopyTo(wave.AsSpan(36)); BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), 8000);
        File.WriteAllBytes(Path.Combine(game, "tone.wav"), wave);
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(
            Variable("ended", OperandType.Integer, VariableScope.Global, "0"), Wait("TRUE", 10000)));
        scripts.Add("end.lsb", Script(Calc("ended = ended + 1")));
        var cabinetCommand = Command(CommandType.SaveCabinet, ("Act", ExpressionParser.Parse("TRUE")), ("Targets", new List<LiveParser>()));
        cabinetCommand.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse("\"cabinet\"")));
        scripts.Add("cabinet.lsb", Script(cabinetCommand, Wait("TRUE", 10000)));
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        using var original = new LmVm(scripts) { Files = files }; original.AttachSaves(new(new(), save, game));
        original.Scene.Create("group", SceneObjectKind.Box);
        original.Scene.Create("movie", SceneObjectKind.Cinema, "group"); original.SetProperty("movie", PropertyType.PR_SOURCE, "movie.lcm");
        original.Scene.Create("motion", SceneObjectKind.Image, "group");
        original.SetProperty("motion", PropertyType.PR_LEFT, 100); original.SetProperty("motion", PropertyType.PR_TOP, 200);
        original.SetProperty("motion", PropertyType.PR_SOURCE, "motion.lmt"); original.SetProperty("motion", PropertyType.PR_REPEAT, repeat);
        original.SetProperty("motion", PropertyType.PR_ONPLAYEND, "end.lsb");
        original.Scene.Create("menu", SceneObjectKind.PreviewMenu); original.SetProperty("menu", PropertyType.PR_SOURCE, "menu.lpm");
        original.SetProperty("menu", PropertyType.PR_ONPLAYEND, "end.lsb");
        original.Start("main.lsb"); original.Update(0); original.SelectMenu("menu", 0); original.Update(checkpoint);
        if (cabinet)
        {
            original.Scene.Reparent(original.Scene.Find("group")!, SceneGraph.BackSurface);
            original.Start("cabinet.lsb"); original.Update(checkpoint);
        }
        string fingerprint = original.GetSaveFingerprint(); Assert.True(original.SaveGame(0, "cinema checkpoint"));
        using var reopenedFiles = GameFileSystem.Open(game, saveDirectory: save);
        using var restored = new LmVm(scripts) { Files = reopenedFiles }; restored.AttachSaves(new(new(), save, game));
        Assert.True(restored.LoadGame(0)); Assert.Equal(fingerprint, restored.GetSaveFingerprint());
        Assert.Equal(original.Scene.Find("motion")!.Cinema!.MotionState, restored.Scene.Find("motion")!.Cinema!.MotionState);
        foreach (int elapsed in new[] { 17, 50, 100, 250 })
        {
            original.Update(checkpoint + elapsed); restored.Update(elapsed);
            Assert.Equal(original.GetSaveFingerprint(), restored.GetSaveFingerprint());
            Assert.Equal(original.Expressions.Evaluator.Evaluate("ended"), restored.Expressions.Evaluator.Evaluate("ended"));
        }
        Assert.Empty(original.Diagnostics.Errors); Assert.Empty(restored.Diagnostics.Errors);
    }
}
