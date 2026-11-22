using LiveMaker.Core.Host;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Video;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Audio;

public sealed class ExternalMediaTests
{
    [Fact]
    public void MissingBackendLeavesStoppedMediaAndDoesNotCreateFiles()
    {
        string directory = TestArtifacts.DirectoryFor("external-absent");
        using var backend = new FfmpegBackend(directory, Path.Combine(directory, "missing.exe"), Path.Combine(directory, "missing-probe.exe"));
        using var audio = new MixerAudioHost(new(), external: backend);
        using var video = new FfmpegVideoHost(backend, audio);
        video.Load("v", "test.wmv", new byte[] { 1, 2, 3 }, 0); video.Play("v", false, 0);
        audio.Load("a", "test.wma", new byte[] { 1, 2, 3 }, 0); audio.Play("a", false, 0);
        Assert.False(video.GetPlayback("v").Playing); Assert.False(audio.GetPlayback("a").Playing);
        Assert.Null(video.GetFrame("v")); Assert.Empty(Directory.GetDirectories(directory));
    }

    [Theory]
    [InlineData("mpeg1.mpg")]
    [InlineData("mpeg2.mpg")]
    [InlineData("movie.avi")]
    [InlineData("movie.wmv")]
    [InlineData("movie.asf")]
    [InlineData("tone.wma")]
    [InlineData("tone.mp3")]
    public async Task ExternalFormatsDecodeWithStableClockPauseSeekAndNonSilentAudio(string name)
    {
        string root = TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA");
        using var backend = new FfmpegBackend(TestArtifacts.DirectoryFor("external-decode"));
        if (!backend.Available) Assert.Skip("Install ffmpeg and ffprobe, or set LM_FFMPEG/LM_FFPROBE.");
        var asset = backend.Prepare(File.ReadAllBytes(Path.Combine(root, name)));
        Assert.NotNull(asset); Assert.InRange(asset.Info.DurationMs, 2800, 3300);
        Assert.True(asset.Info.HasAudio);
        using var mixer = new AudioMixer(); var clip = backend.Audio(asset);
        mixer.Play("v", clip);
        Assert.True(await mixer.WaitForBufferAsync("v", TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(10)));
        float[] pcm = new float[24000]; mixer.Render(pcm);
        Assert.Contains(pcm, s => Math.Abs(s) > .01f);
        if (name == "movie.avi") // build/generate-media.ps1: PCM mono, sine amplitude 1/8
        {
            Assert.True(asset.Info.MonoAudio);
            Assert.InRange(pcm.Max(), .1248f, .1251f);
            for (int i = 0; i < pcm.Length; i += 2) Assert.Equal(pcm[i], pcm[i + 1]);
        }
        Assert.Equal(TimeSpan.FromMilliseconds(250), mixer.GetState("v")!.Position);
        mixer.Pause("v"); mixer.Render(pcm); Assert.All(pcm, s => Assert.Equal(0, s));
        mixer.Seek("v", TimeSpan.FromMilliseconds(1500));
        Assert.True(await mixer.WaitForBufferAsync("v", TimeSpan.FromMilliseconds(1750), TimeSpan.FromSeconds(10)));
        mixer.Pause("v", false); mixer.Render(pcm);
        Assert.Equal(TimeSpan.FromMilliseconds(1750), mixer.GetState("v")!.Position);
        Assert.Contains(pcm, s => Math.Abs(s) > .01f); Assert.Equal(0, mixer.UnderrunFrames);
    }
}
