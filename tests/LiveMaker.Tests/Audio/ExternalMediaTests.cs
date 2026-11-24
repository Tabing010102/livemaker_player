using LiveMaker.Core.Host;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
        var messages = new List<string>();
        var backend = new FfmpegBackend(Path.Combine(directory, "missing"), messages.Add);
        using var audio = new MixerAudioHost(new(), external: backend);
        using var video = new FfmpegVideoHost(backend, audio);
        video.Load("v", "test.wmv", new byte[] { 1, 2, 3 }, 0); video.Play("v", false, 0);
        audio.Load("a", "test.wma", new byte[] { 1, 2, 3 }, 0); audio.Play("a", false, 0);
        Assert.False(video.GetPlayback("v").Playing); Assert.False(audio.GetPlayback("a").Playing);
        Assert.Equal(0, video.GetPlayback("v").DurationMs); Assert.Equal(0, audio.GetPlayback("a").DurationMs);
        Assert.Single(messages);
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
        var backend = RequireBackend();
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

    internal static FfmpegBackend RequireBackend()
    {
        string dir = TestResources.RequireEnvironmentDirectory("LM_FFMPEG_DIR");
        var backend = new FfmpegBackend(dir);
        if (!backend.Available) Assert.Skip(backend.LastError!);
        return backend;
    }

    [Fact]
    public void StoppedMovieReleasesItsSourceAndBudgetEntry()
    {
        var backend = RequireBackend(); using var audio = new MixerAudioHost(new()); using var video = new FfmpegVideoHost(backend, audio);
        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Load()
        {
            var bytes = File.ReadAllBytes(Path.Combine(TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA"), "movie.avi"));
            video.Load("v", "movie.avi", bytes, 0);
            Assert.Equal(bytes.Length, audio.Statistics.PinnedBytes);
            return new(bytes);
        }
        var source = Load(); video.Stop("v"); GC.Collect();
        Assert.False(source.IsAlive); Assert.Equal(0, audio.Statistics.Bytes);
        GC.KeepAlive(video); GC.KeepAlive(backend);
    }

    [Theory]
    [InlineData("movie.avi"), InlineData("movie.wmv"), InlineData("movie.asf"), InlineData("mpeg1.mpg"), InlineData("mpeg2.mpg"), InlineData("tone.mp3"), InlineData("tone.wma")]
    public void AllSamplesAndPixelsMatchReferenceCli(string name)
    {
        var backend = RequireBackend(); string root = TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA");
        string reference = Path.Combine(TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA_REFERENCE"), name);
        var asset = Assert.IsType<FfmpegAsset>(backend.Prepare(File.ReadAllBytes(Path.Combine(root, name))));
        long length = backend.Audio(asset).FrameCount;
        using var pcm = new FfmpegPcm(asset, length);
        var expected = MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(reference + ".f32"));
        Assert.InRange(expected.Length, 1, length * 2);
        var samples = new float[8192]; int count, offset = 0; float pcmDiff = 0;
        while ((count = pcm.Read(samples, 0, samples.Length)) > 0)
            for (int i = 0; i < count; i++, offset++) pcmDiff = Math.Max(pcmDiff, Math.Abs(samples[i] - (offset < expected.Length ? expected[offset] : 0)));
        Assert.Equal(length * 2, offset); Assert.InRange(pcmDiff, 0, 1e-5f);
        int frameCount = 0, pixelDiff = 0;
        if (asset.Info.HasVideo)
        {
            using var raw = File.OpenRead(reference + ".rgba"); var buffer = new byte[asset.Info.Width * asset.Info.Height * 4];
            using var picture = new FfmpegPicture(asset);
            var pixels = new byte[buffer.Length];
            while (double.IsFinite(picture.NextMs))
            {
                Assert.True(picture.ReadThrough(picture.NextMs, CancellationToken.None) >= 0);
                picture.CopyPixels(pixels); raw.ReadExactly(buffer);
                for (int i = 0; i < buffer.Length; i++) pixelDiff = Math.Max(pixelDiff, Math.Abs(buffer[i] - pixels[i]));
                frameCount++;
            }
            Assert.Equal(-1, raw.ReadByte()); Assert.Equal(0, pixelDiff);
        }
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("media-reference"), name + ".txt"),
            $"frames={length} cliFrames={expected.Length / 2} pcmMaxAbs={pcmDiff:R} videoFrames={frameCount} rgbaMaxAbs={pixelDiff}\n");
    }
}
