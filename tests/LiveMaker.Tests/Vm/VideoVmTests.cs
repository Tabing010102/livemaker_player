using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class VideoVmTests
{
    [Fact]
    public void MovieUsesMillisecondsAnimationPauseEndEventReplayAndFadeDeletion()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("video-vm")); files.WriteAllBytes("mem:clip.avi", [0]);
        using var video = new TimelineVideo();
        var source = new MemoryScriptSource();
        var movie = Command(CommandType.Movie);
        foreach (var (p, value) in new[] { (PropertyType.PR_NAME, "\"movie\""), (PropertyType.PR_SOURCE, "\"mem:clip.avi\""), (PropertyType.PR_ONPLAYEND, "\"end.lsb\"") })
            movie.Components.Add(new(p, ExpressionParser.Parse(value)));
        source.Add("main.lsb", Script(movie, Wait("TRUE", 10000)));
        source.Add("end.lsb", Script(Calc("ended=ended+1")));
        source.Add("replay.lsb", Script(Command(CommandType.MediaPlay, ("Target", ExpressionParser.Parse("\"movie\""))), Wait("TRUE", 10000)));
        source.Add("stop.lsb", Script(Command(CommandType.MovieStop, ("Target", ExpressionParser.Parse("\"movie\"")), ("Time", ExpressionParser.Parse("100"))), Wait("TRUE", 10000)));
        using var vm = new LmVm(source, video: video) { Files = files };
        vm.Expressions.Variables.Declare("ended", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Start("main.lsb"); vm.Update(0);
        Assert.Equal(16, vm.GetProperty("movie", PropertyType.PR_COMPOTYPE).AsInt());
        Assert.Equal(1000, vm.GetProperty("movie", PropertyType.PR_COUNT).AsInt()); Assert.Equal(160, vm.GetProperty("movie", PropertyType.PR_WIDTH).AsInt());
        vm.Update(300); Assert.Equal(300, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt());
        vm.SaveGame(0, "movie checkpoint"); Assert.True(vm.LoadGame(0));
        Assert.Equal(300, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt()); Assert.True(vm.GetProperty("movie", PropertyType.PR_PLAYING).AsBool());
        vm.SetProperty("movie", PropertyType.PR_ANIPAUSED, true); vm.Update(2000);
        Assert.Equal(300, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt()); Assert.Equal(0, vm.Expressions.Evaluator.Evaluate("ended").AsInt());
        vm.SetProperty("movie", PropertyType.PR_ANIPAUSED, false); vm.SetProperty("movie", PropertyType.PR_INDEX, 900); vm.Update(2100); vm.Update(2101);
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("ended").AsInt());
        Assert.False(vm.GetProperty("movie", PropertyType.PR_PLAYING).AsBool()); Assert.NotNull(vm.Scene.Find("movie"));
        vm.Start("replay.lsb"); vm.Update(2200); Assert.True(vm.GetProperty("movie", PropertyType.PR_PLAYING).AsBool());
        vm.SetProperty("movie", PropertyType.PR_REPEAT, true); vm.Update(3700);
        Assert.Equal(500, vm.GetProperty("movie", PropertyType.PR_INDEX).AsInt()); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("ended").AsInt());
        vm.Start("stop.lsb"); vm.Update(3800); Assert.NotNull(vm.Scene.Find("movie")); vm.Update(3900);
        Assert.Null(vm.Scene.Find("movie")); Assert.Empty(vm.Diagnostics.Errors);
    }

    private sealed class TimelineVideo : IVideoHost, IDisposable
    {
        private readonly MixerAudioHost host = new(new(1000), virtualClock: true);
        public void Load(string name, string source, ReadOnlyMemory<byte> data, long now) => host.LoadClip(name, AudioClip.Silence(1000, 1000));
        public void Play(string name, bool repeat, long now, double fadeInMs = 0) => host.Play(name, repeat, now, fadeInMs);
        public void Stop(string name) => host.Stop(name);
        public void SetPaused(string name, bool paused, long now) => host.SetPaused(name, paused, now);
        public void Seek(string name, double positionMs, long now) => host.Seek(name, positionMs, now);
        public void SetVolume(string name, double volume, double balance) => host.SetVolume(name, volume, balance);
        public void SetRepeat(string name, bool repeat, double? positionMs = null) => host.SetRepeat(name, repeat);
        public bool FadeOut(string name, double durationMs, string? retiringName = null) => host.FadeOut(name, durationMs);
        public AudioPlayback GetPlayback(string name) => host.GetPlayback(name);
        public void Update(long now) => host.Update(now);
        public VideoSize GetSize(string name) => new(160, 96);
        public RgbaImage? GetFrame(string name) => null;
        public void Dispose() => host.Dispose();
    }
}
