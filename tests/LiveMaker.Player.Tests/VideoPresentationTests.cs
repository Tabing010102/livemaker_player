using System.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Text;
using LiveMaker.Media.Video;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class VideoPresentationTests
{
    [Fact]
    public void HiddenPixelFontUsesNativeMetricsAndCoverage()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        string evidence = TestArtifacts.DirectoryFor("lft-gpu");
        using var window = new PlayerWindow(100, 60, 100, 60, true);
        using var fonts = new FontProvider(new()); fonts.AddPixelFont(new(LftFixture.Create(), LmEncoding.Cp932));
        using var renderer = new PresentationRenderer(100, 60, 100, 60, fonts);
        var layout = new TextLayout(fonts).Layout([new TextRun("Aあ", new() { FontFamily = "Pixel Test", Size = 8, Color = new(255, 255, 255) })], new(100));
        renderer.SetScene(new([new TextItem(layout, new(10, 10))])); renderer.Render(TimeSpan.Zero);
        var image = renderer.Capture();
        Assert.Equal(255, image.Pixels[(10 * 100 + 11) * 4]);
        Assert.InRange(image.Pixels[(10 * 100 + 10) * 4], 127, 129);
        Assert.Equal(255, image.Pixels[(11 * 100 + 14) * 4]);
        renderer.SavePng(Path.Combine(evidence, "pixel-font.png"));
    }

    [Fact]
    public void WmaRunsThroughPlayerOutputAndPauseUsesTheDeviceClock()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        string? root = Environment.GetEnvironmentVariable("LM_TEST_MEDIA");
        if (root is null || !Directory.Exists(root)) Assert.Skip("Set LM_TEST_MEDIA.");
        string evidence = TestArtifacts.DirectoryFor("wma-output");
        var backend = RequireBackend();
        using var window = new PlayerWindow(160, 96, 160, 96, true);
        using var audio = new MixerAudioHost(new(), external: backend);
        using var output = new Audio.RaylibAudioOutput(audio.Mixer);
        audio.Load("wma", "tone.wma", File.ReadAllBytes(Path.Combine(root, "tone.wma")), 0); audio.Play("wma", false, 0);
        var clock = Stopwatch.StartNew();
        while (audio.GetPlayback("wma").PositionMs < 500 && clock.ElapsedMilliseconds < 6000) Thread.Sleep(10);
        audio.SetPaused("wma", true, 0); double paused = audio.GetPlayback("wma").PositionMs;
        Assert.InRange(paused, 500, 700); Thread.Sleep(100); Assert.Equal(paused, audio.GetPlayback("wma").PositionMs);
        audio.SetPaused("wma", false, 0);
        while (audio.GetPlayback("wma").Playing && clock.ElapsedMilliseconds < 7000) Thread.Sleep(10);
        Assert.False(audio.GetPlayback("wma").Playing); Assert.Equal(0, Audio.RaylibAudioOutput.CallbackFailures);
        File.WriteAllText(Path.Combine(evidence, "device-position.txt"), $"paused_ms={paused:R}\nend_ms={audio.GetPlayback("wma").PositionMs:R}\nwall_ms={clock.ElapsedMilliseconds}\nunderrun_frames={audio.Mixer.UnderrunFrames}\n");
    }

    [Theory]
    [InlineData("mpeg1.mpg")]
    [InlineData("mpeg2.mpg")]
    [InlineData("movie.avi")]
    [InlineData("movie.wmv")]
    [InlineData("movie.asf")]
    public void HiddenVideoFramesFollowAudioPositionAndKeepLastFrame(string name)
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        string? root = Environment.GetEnvironmentVariable("LM_TEST_MEDIA");
        if (root is null || !Directory.Exists(root)) Assert.Skip("Set LM_TEST_MEDIA to generated test media.");
        string evidence = TestArtifacts.DirectoryFor("video-" + name);
        var backend = RequireBackend();
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(backend, audio);
        using var files = GameFileSystem.Open(root);
        using var window = new PlayerWindow(200, 140, 200, 140, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(200, 140, 200, 140, fonts) { TextureBudgetBytes = 0 };
        video.ImageInvalidated = renderer.Invalidate;
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        using var vm = new LmVm(new MemoryScriptSource(), textMeasurer: text, audio: audio, video: video) { Files = files };
        var movie = vm.Scene.Create("movie", SceneObjectKind.Movie);
        vm.SetProperty(movie.Name, PropertyType.PR_SOURCE, name);
        vm.SetProperty(movie.Name, PropertyType.PR_LEFT, 20); vm.SetProperty(movie.Name, PropertyType.PR_TOP, 20);
        vm.SetProperty(movie.Name, PropertyType.PR_OVERLAY, name is "movie.wmv" or "movie.asf");
        video.Play(movie.Name, false, 0);
        Assert.True(vm.GetProperty(movie.Name, PropertyType.PR_PLAYING).AsBool());
        var presenter = new ScenePresenter(vm, media, text, fonts);
        var clock = Stopwatch.StartNew();
        var initial = presenter.Build(); var firstSprite = Assert.Single(initial.Items.OfType<SpriteItem>());
        Assert.NotNull(firstSprite.TextureRevision); // first paint already has a real frame
        var snapshot = presenter.Build(updateHits: false, retainMovieFrames: true);
        renderer.SetScene(initial); renderer.Render(TimeSpan.Zero);
        renderer.TrimTextures([]); var textureStats = renderer.TextureStatistics;
        renderer.SavePng(Path.Combine(evidence, "start.png"));
        var first = renderer.Capture();
        audio.Update(1000); var position = video.GetPlayback(movie.Name).PositionMs;
        Assert.Equal(1000, position);
        // All five generated streams have an actual picture at exactly 1 s, including the 1/30 AVI time base.
        while (video.GetFramePositionMs(movie.Name) < position && clock.ElapsedMilliseconds < 10000) { video.GetFrame(movie.Name); Thread.Sleep(10); }
        Assert.Equal(position, video.GetFramePositionMs(movie.Name));
        double framePosition = video.GetFramePositionMs(movie.Name);
        var later = presenter.Build(); var nextSprite = Assert.Single(later.Items.OfType<SpriteItem>());
        Assert.Same(firstSprite.Image, nextSprite.Image); Assert.True(nextSprite.TextureRevision > firstSprite.TextureRevision);
        renderer.TransitionTo(later, FlipEffect.Fade, TimeSpan.FromSeconds(1), TimeSpan.Zero);
        renderer.Render(TimeSpan.Zero); Assert.Equal(first.Pixels, renderer.Capture().Pixels);
        renderer.Render(TimeSpan.FromSeconds(1)); renderer.TrimTextures([]);
        Assert.Equal(textureStats.Misses, renderer.TextureStatistics.Misses); Assert.Equal(0, renderer.TextureStatistics.Evictions);
        renderer.SavePng(Path.Combine(evidence, "one-second.png"));
        Assert.False(first.Pixels.SequenceEqual(renderer.Capture().Pixels));
        Assert.Equal(first.Pixels, renderer.CaptureScene(snapshot).Pixels);
        vm.SetProperty(movie.Name, PropertyType.PR_ANIPAUSED, true); audio.Update(1500);
        Assert.Equal(position, video.GetPlayback(movie.Name).PositionMs);
        vm.SetProperty(movie.Name, PropertyType.PR_ANIPAUSED, false); audio.Update(5500);
        Assert.False(vm.GetProperty(movie.Name, PropertyType.PR_PLAYING).AsBool());
        Assert.NotNull(video.GetFrame(movie.Name));
        File.WriteAllText(Path.Combine(evidence, "positions.txt"), $"count_ms={video.GetPlayback(movie.Name).DurationMs:R}\nindex_at_1000={position:R}\nvideo_at_1000={framePosition:R}\nindex_at_end={video.GetPlayback(movie.Name).PositionMs:R}\nunderrun_frames={audio.Mixer.UnderrunFrames}\n");
        int entries = renderer.TextureStatistics.Entries;
        vm.Scene.Delete(movie.Name); Assert.Null(video.GetFrame(movie.Name)); Assert.Equal(entries - 1, renderer.TextureStatistics.Entries);
        renderer.SetScene(presenter.Build()); renderer.TrimTextures([]); Assert.Equal(0, renderer.TextureStatistics.Bytes);
    }

    private static FfmpegBackend RequireBackend()
    {
        string? dir = Environment.GetEnvironmentVariable("LM_FFMPEG_DIR");
        if (string.IsNullOrWhiteSpace(dir)) Assert.Skip("Set LM_FFMPEG_DIR.");
        var backend = new FfmpegBackend(dir);
        if (!backend.Available) Assert.Skip(backend.LastError!);
        return backend;
    }
}
