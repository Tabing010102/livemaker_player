using LiveMaker.Core.Archive;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Tests.Cinema;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class CinemaIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CinemaCommandWaitsForVirtualCompletionAndOnlyNotifiesWithoutAutoScrap(bool scrap)
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:test/movie.lcm", CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Box(), 6)).OriginalBytes.Span);
        var scripts = new MemoryScriptSource();
        scripts.Add("main.lsb", Script(Variable("ended", OperandType.Integer, VariableScope.Global, "0"),
            New(CommandType.Cinema, "movie", "mem:test/movie.lcm", (PropertyType.PR_AUTOSCRAP, scrap ? "TRUE" : "FALSE"), (PropertyType.PR_ONPLAYEND, "\"end.lsb\"")),
            Wait("GetProp(\"movie\", PR_PLAYING)", 0), Calc("ended = ended + 10"), Wait("TRUE", 10000)));
        scripts.Add("end.lsb", Script(Calc("ended = ended + 1")));
        var vm = new LmVm(scripts) { Files = files }; vm.Start("main.lsb"); vm.Update(0);
        Assert.True(vm.GetProperty("movie", PropertyType.PR_PLAYING).AsBool());
        Assert.Equal(6, vm.GetProperty("movie", PropertyType.PR_COUNT).AsInt());
        vm.Update(83); Assert.Equal(5, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt());
        Assert.Equal(0, vm.Expressions.Evaluator.Evaluate("ended").AsInt());
        vm.Update(100); vm.Update(101);
        Assert.Equal(scrap ? 10 : 11, vm.Expressions.Evaluator.Evaluate("ended").AsInt());
        Assert.False(vm.GetProperty("movie", PropertyType.PR_PLAYING).AsBool());
        if (scrap) Assert.Null(vm.Scene.Find("movie"));
        else Assert.Equal(5, vm.Scene.Find("movie")!.Cinema!.Frame);
        vm.Update(200); Assert.Equal(scrap ? 10 : 11, vm.Expressions.Evaluator.Evaluate("ended").AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void MotionOwnsPoseKeepsAnchorAndFinalStateWhileExplicitMovementRefreshesOnlyOneAxis()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        var transform = CinemaFixture.Transform with { Position = new(new(2, 3), new(12, 13)), Opacity = new(1, 255), Rotation = new(90, 90) };
        files.WriteAllBytes("mem:test/flash.lmt", CinemaFixture.Document(111, true, 0, new(2, 3), true,
            new CinemaFixture.Track(new CinemaText("test", 0, "", 20, 0, 0, 0xffffff, 1, transform), 6)).OriginalBytes.Span);
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Wait("TRUE", 10000)));
        var vm = new LmVm(scripts) { Files = files }; vm.Start("main.lsb");
        var item = vm.Scene.Create("motion", SceneObjectKind.Image);
        vm.SetProperty(item.Name, PropertyType.PR_LEFT, 100); vm.SetProperty(item.Name, PropertyType.PR_TOP, 200);
        vm.SetProperty(item.Name, PropertyType.PR_SOURCE, "mem:test/flash.lmt");
        vm.SetProperty(item.Name, PropertyType.PR_ALPHA, 20);
        vm.Update(0); vm.Update(50);
        Assert.Equal(new CinemaPoint(106, 206), item.Cinema!.MotionState!.Element!.Pose.Position);
        Assert.NotEqual(20, item.Get(PropertyType.PR_ALPHA).AsInt());
        vm.SetProperty(item.Name, PropertyType.PR_LEFT, 300);
        Assert.Equal(new CinemaPoint(306, 206), item.Cinema.MotionState.Element!.Pose.Position);
        vm.SetProperty(item.Name, PropertyType.PR_ANIPAUSED, true); vm.Update(2000);
        Assert.Equal(3, item.Cinema.Frame);
        vm.SetProperty(item.Name, PropertyType.PR_ANIPAUSED, false); vm.Update(2050);
        Assert.True(item.Cinema.Clock.IsComplete); Assert.Equal(new CinemaPoint(310, 210), item.Cinema.MotionState.Element!.Pose.Position);
        vm.Update(9000); Assert.Equal(new CinemaPoint(310, 210), item.Cinema.MotionState.Element!.Pose.Position);
        Assert.Equal(64, vm.GetProperty(item.Name, PropertyType.PR_ANGLE).AsInt());
        Assert.Equal(Math.PI / 2, vm.GetProperty(item.Name, PropertyType.PR_FLOATANGLE).AsFloat());
        vm.SetProperty(item.Name, PropertyType.PR_SOURCE, ""); Assert.Null(item.Cinema);
    }

    [Fact]
    public void RepeatSeekPauseReplayAndMovieStopUseFramesAndCleanUpAudio()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:test/movie.lcm", CinemaFixture.Document(112, false, 2, default, false,
            new CinemaFixture.Track(CinemaFixture.Box(), 6),
            new CinemaFixture.Track(new CinemaSound("tone.wav", new(1000, 500), new(2500, 1000), 0, 0), 5)).OriginalBytes.Span);
        files.WriteAllBytes("mem:test/tone.wav", [1]);
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Wait("TRUE", 10000)));
        scripts.Add("play.lsb", Script(Command(CommandType.MediaPlay, ("Target", ExpressionParser.Parse("\"movie\""))), Wait("TRUE", 10000)));
        scripts.Add("stop.lsb", Script(Command(CommandType.MovieStop, ("Target", ExpressionParser.Parse("\"movie\"")))));
        var audio = new RecordingAudio(); var vm = new LmVm(scripts, audio: audio) { Files = files }; vm.Start("main.lsb");
        vm.Scene.Create("movie", SceneObjectKind.Cinema); vm.SetProperty("movie", PropertyType.PR_SOURCE, "mem:test/movie.lcm");
        vm.SetProperty("movie", PropertyType.PR_REPEAT, true); vm.SetProperty("movie", PropertyType.PR_VOLUME, 500);
        vm.Update(0); Assert.Single(audio.Loaded); Assert.Equal(.5, audio.Volume);
        Assert.Equal((.5, .25), audio.AtPlay);
        vm.Update(100); Assert.Equal(2, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt()); Assert.Equal(2, audio.Loaded.Count);
        vm.SetProperty("movie", PropertyType.PR_PAUSED, true); vm.Update(1000); Assert.Equal(2, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt()); Assert.True(audio.Paused);
        vm.SetProperty("movie", PropertyType.PR_PAUSED, false); vm.SetProperty("movie", PropertyType.PR_INDEX, 4);
        Assert.Equal(4, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt()); Assert.InRange(audio.Position, 66, 67);
        vm.Start("play.lsb"); vm.Update(1000); Assert.Equal(0, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt());
        vm.Scene.Create("cabinet", SceneObjectKind.Cabinet, "\x03");
        vm.Scene.Reparent(vm.Scene.Find("movie")!, "cabinet"); Assert.True(audio.Paused);
        vm.Update(5000); Assert.Equal(0, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt());
        vm.Scene.Reparent(vm.Scene.Find("movie")!, ""); vm.Update(5017);
        Assert.Equal(1, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt()); Assert.False(audio.Paused);
        vm.Start("stop.lsb"); vm.Update(5018); Assert.Null(vm.Scene.Find("movie")); Assert.Empty(audio.Active);
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void MovieStopRetainsCinemaFadeAcrossTimelineAndPropertyUpdates()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:test/movie.lcm", CinemaFixture.Document(
            new CinemaFixture.Track(new CinemaSound("tone.wav", new(800, 1000), new(-5000, 0), 0, 0), 60)).OriginalBytes.Span);
        files.WriteAllBytes("mem:test/tone.wav", MediaHostTests.ConstantWave());
        var scripts = new MemoryScriptSource();
        scripts.Add("main.lsb", Script(New(CommandType.Cinema, "movie", "mem:test/movie.lcm", (PropertyType.PR_VOLUME, "500")),
            Command(CommandType.MovieStop, ("Target", ExpressionParser.Parse("\"movie\"")), ("Time", ExpressionParser.Parse("200"))), Wait("TRUE", 10000)));
        using var audio = new MixerAudioHost(new(1000), virtualClock: true);
        using var vm = new LmVm(scripts, audio: audio) { Files = files };
        vm.Start("main.lsb"); vm.Update(0);
        var start = Assert.Single(audio.Mixer.CaptureVoices());
        Assert.Equal((.4f, -.5f), (start.Gain, start.Pan)); Assert.True(start.StopAfterFade);
        vm.Update(50); vm.SetProperty("movie", PropertyType.PR_VOLUME, 1000);
        vm.Update(100);
        var middle = Assert.Single(audio.Mixer.CaptureVoices());
        Assert.True(middle.StopAfterFade); Assert.Equal(100, middle.FadeElapsed);
        Assert.Equal(start.Gain * Math.Pow(1e-5 / start.Gain, .25), middle.Gain, 6);
        vm.Update(199); Assert.True(Assert.Single(audio.Mixer.CaptureVoices()).Gain < middle.Gain);
        vm.Update(200); Assert.Null(vm.Scene.Find("movie")); Assert.Empty(audio.Mixer.CaptureVoices());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void LargeUpdateCrossesShortSoundTrackWithoutLosingStartAndStop()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:test/movie.lcm", CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Box(), 6),
            new CinemaFixture.Track(new CinemaSound("tone.wav", new(1000, 1000), new(0, 0), 0, 0), 1, Start: 2)).OriginalBytes.Span);
        files.WriteAllBytes("mem:test/tone.wav", [1]);
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Wait("TRUE", 10000)));
        var audio = new RecordingAudio(); var vm = new LmVm(scripts, audio: audio) { Files = files }; vm.Start("main.lsb");
        vm.Scene.Create("movie", SceneObjectKind.Cinema); vm.SetProperty("movie", PropertyType.PR_SOURCE, "mem:test/movie.lcm");
        vm.Update(0); Assert.Empty(audio.Loaded); vm.Update(100);
        Assert.Single(audio.Loaded); Assert.Empty(audio.Active); Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void PreviewMotionFinishesAfterClickAndIdleExitDoesNotStarveWaitingScript()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:test/menu.lpm", System.Text.Encoding.UTF8.GetBytes("""
            <?xml version="1.0" encoding="utf-8"?><PrevMenu><Version>106</Version><Width>32</Width><Height>24</Height>
            <Button><Item><Name>start</Name><SettleImagePath>selected.lmt</SettleImagePath></Item></Button></PrevMenu>
            """));
        files.WriteAllBytes("mem:test/selected.lmt", CinemaFixture.Document(111, true, 0, default, true,
            new CinemaFixture.Track(CinemaFixture.Box(), 6)).OriginalBytes.Span);
        var idleExit = Command(CommandType.Exit); idleExit.NotUpdate = 0;
        var scripts = new MemoryScriptSource();
        scripts.Add("main.lsb", Script(Variable("result", OperandType.String, VariableScope.Global, "\"\""),
            New(CommandType.PrevMenuNew, "menu", "mem:test/menu.lpm", (PropertyType.PR_ONSELECT, "\"click.lsb\""),
                (PropertyType.PR_ONPLAYEND, "\"end.lsb\""), (PropertyType.PR_ONIDLE, "\"idle.lsb\"")),
            Wait("result != \"click:start\"", 0), Calc("result = result ++ \"done\"")));
        scripts.Add("click.lsb", Script(Calc("result = \"click:\"")));
        scripts.Add("end.lsb", Script(Calc("result = result ++ @ParamStr[0]")));
        scripts.Add("idle.lsb", Script(idleExit));
        var vm = new LmVm(scripts) { Files = files }; vm.Start("main.lsb"); vm.Update(0);
        Assert.Equal(1, vm.GetProperty("menu", PropertyType.PR_COUNT).AsInt());
        Assert.True(vm.SelectMenu("menu", 0)); vm.Update(0); vm.Update(50);
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.Equal("click:", vm.Expressions.Evaluator.Evaluate("result").AsString());
        vm.Update(100); vm.Update(101);
        Assert.Equal("click:startdone", vm.Expressions.Evaluator.Evaluate("result").AsString());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void OfficialDefaultTracePassesTheTitleToDialogue()
    {
        using var files = GameFileSystem.Open(Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage"));
        var vm = LmVm.FromGame(files); var choices = new List<string>();
        vm.Diagnostics.Trace += e => { if (e.Kind == "choice") choices.Add(e.Detail); };
        for (long now = 0; now <= 60000 && vm.PageCount < 1 && vm.State != VmState.Faulted; now += 16)
        {
            if (now % 160 == 0) vm.AutoInput();
            vm.Update(now);
        }
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.True(vm.PageCount > 0, $"No page at {vm.Location}. Choices: {string.Join(',', choices)}. Objects: {string.Join(';', vm.Scene.Objects.Select(o => $"{o.Name}:{o.Kind}:parent={o.Parent}:key={o.Get(PropertyType.PR_HANDLEKEY)}:paused={o.Get(PropertyType.PR_PAUSED)}:select={o.Get(PropertyType.PR_ONSELECT)}"))}");
        Assert.NotEmpty(choices);
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Name.StartsWith("timeline:", StringComparison.Ordinal));
    }

    internal static LsbCommand New(CommandType type, string name, string source, params (PropertyType Property, string Expression)[] properties)
    {
        var result = Command(type);
        result.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse('"' + name + '"')));
        result.Components.Add(new(PropertyType.PR_SOURCE, ExpressionParser.Parse('"' + source + '"')));
        foreach (var (property, expression) in properties) result.Components.Add(new(property, ExpressionParser.Parse(expression)));
        return result;
    }

    private sealed class RecordingAudio : IAudioHost
    {
        public List<string> Loaded { get; } = [];
        public HashSet<string> Active { get; } = [];
        public double Volume { get; private set; }
        private double pan;
        public (double Volume, double Pan) AtPlay { get; private set; }
        public double Position { get; private set; }
        public bool Paused { get; private set; }
        public void Load(string name, string source, ReadOnlyMemory<byte> data, long now) { Loaded.Add(source); Active.Add(name); Volume = 1; pan = 0; }
        public void Play(string name, bool repeat, long now, double fadeInMs = 0) => AtPlay = (Volume, pan);
        public void Stop(string name) => Active.Remove(name);
        public void SetPaused(string name, bool paused, long now) => Paused = paused;
        public void Seek(string name, double positionMs, long now) => Position = positionMs;
        public void SetVolume(string name, double volume, double balance) => (Volume, pan) = (volume, balance);
        public AudioPlayback GetPlayback(string name) => new(10000, Position, true, Paused, 0);
        public void Update(long now) { }
    }
}
