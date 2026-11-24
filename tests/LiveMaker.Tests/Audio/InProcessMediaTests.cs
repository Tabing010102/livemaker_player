using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Video;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Audio;

public sealed class InProcessMediaTests
{
    [Fact]
    public void MediaAssemblyHasNoProcessStartReference()
    {
        using var file = File.OpenRead(typeof(FfmpegBackend).Assembly.Location);
        using var pe = new PEReader(file);
        var metadata = pe.GetMetadataReader();
        Assert.DoesNotContain(metadata.MemberReferences, h =>
        {
            var method = metadata.GetMemberReference(h);
            if (method.Parent.Kind != HandleKind.TypeReference || metadata.GetString(method.Name) != "Start") return false;
            var type = metadata.GetTypeReference((TypeReferenceHandle)method.Parent);
            return metadata.GetString(type.Namespace) == "System.Diagnostics" && metadata.GetString(type.Name) == "Process";
        });
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA_TIMELINES"), name));

    private static double WaitFrame(FfmpegVideoHost video, double target, double tolerance)
    {
        var elapsed = Stopwatch.StartNew();
        while (video.GetFrame("v") is null || video.GetFramePositionMs("v") < target - tolerance || video.GetFramePositionMs("v") > target)
        {
            Assert.True(elapsed.ElapsedMilliseconds < 5000, $"No picture at {target} ms; last PTS={video.GetFramePositionMs("v")}.");
            Thread.Yield();
        }
        return elapsed.Elapsed.TotalMilliseconds;
    }

    [Fact]
    public void IndexedSeeksCatchUpAndLoopUseOneDecoderAndBoundedPreroll()
    {
        var backend = ExternalMediaTests.RequireBackend();
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(backend, audio);
        video.Load("v", "long.avi", Fixture("long.avi"), 0); video.Play("v", true, 0);
        WaitFrame(video, 0, 0);
        var log = new List<string>();
        var positions = new[] { 6123, 30123, 60123 }; var ms = new double[3, 3];
        for (int pass = 0; pass < 3; pass++) for (int i = 0; i < positions.Length; i++)
        {
            var before = video.Statistics("v");
            long start = Stopwatch.GetTimestamp(); video.Seek("v", positions[i], 0);
            WaitFrame(video, positions[i], 42);
            ms[i, pass] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var after = video.Statistics("v");
            log.Add($"seek_ms={positions[i]} elapsed_ms={ms[i, pass]:F3} frames={after.Decoded - before.Decoded} pts={video.GetFramePositionMs("v"):F3}");
            Assert.Equal(before.Seeks + 1, after.Seeks);
            Assert.InRange(after.Decoded - before.Decoded, 1, 17); // GOP + B-frame reordering, independent of absolute position
        }
        double Median(int i) => new[] { ms[i, 0], ms[i, 1], ms[i, 2] }.Order().ElementAt(1);
        Assert.True(Median(2) <= Median(0) * 4 + 60);

        var prev = video.Statistics("v"); audio.Update(2000); // two seconds consumed without asking the video host for a frame
        double catchup = WaitFrame(video, 62123, 42);
        var caught = video.Statistics("v");
        Assert.Equal(prev.Seeks, caught.Seeks); Assert.InRange(caught.Decoded - prev.Decoded, 47, 49); Assert.InRange(catchup, 0, 500);
        log.Add($"catchup_ms={catchup:F3} frames={caught.Decoded - prev.Decoded} seeks={caught.Seeks - prev.Seeks}");
        double duration = video.GetPlayback("v").DurationMs;
        video.Seek("v", duration - 100, 2000); WaitFrame(video, duration - 100, 43);
        prev = video.Statistics("v"); audio.Update(2200);
        double wrap = video.GetPlayback("v").PositionMs;
        Assert.InRange(wrap, 99, 101); double loop = WaitFrame(video, wrap, 42);
        Assert.Equal(prev.Seeks + 1, video.Statistics("v").Seeks); Assert.InRange(loop, 0, 500);
        log.Add($"loop_ms={loop:F3} clock_ms={wrap:F3} pts={video.GetFramePositionMs("v"):F3}");
        File.WriteAllLines(Path.Combine(TestArtifacts.DirectoryFor("media-timeline"), "timings.txt"), log);
    }

    [Fact]
    public void VideoEofHoldsTheSameImageWithoutReadingUntilSeek()
    {
        var backend = ExternalMediaTests.RequireBackend();
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(backend, audio);
        video.Load("v", "short-video.avi", Fixture("short-video.avi"), 0); video.Play("v", false, 0);
        WaitFrame(video, 0, 0); audio.Update(2000); WaitFrame(video, 1500, 650);
        var image = video.GetFrame("v"); double pts = video.GetFramePositionMs("v"); var eof = video.Statistics("v");
        for (int time = 2010; time <= 4950; time += 10) { audio.Update(time); Assert.Same(image, video.GetFrame("v")); }
        Assert.Equal(eof, video.Statistics("v")); Assert.Equal(pts, video.GetFramePositionMs("v"));
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("media-timeline"), "eof.txt"), $"last_pts={pts:R} decoded={eof.Decoded} reads={eof.Reads} seeks={eof.Seeks}\n");
        video.Seek("v", 4000, 4950); WaitFrame(video, pts, 0); Assert.Equal(image!.Pixels, video.GetFrame("v")!.Pixels);
    }

    [Fact]
    public void VariableRateUsesLatestNonFuturePtsAcrossTheGap()
    {
        var backend = ExternalMediaTests.RequireBackend();
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(backend, audio);
        video.Load("v", "vfr.mkv", Fixture("vfr.mkv"), 0); video.Play("v", false, 0);
        audio.Update(500); WaitFrame(video, 360, 0); var held = video.GetFrame("v");
        audio.Update(999); Assert.Same(held, video.GetFrame("v")); Assert.Equal(360, video.GetFramePositionMs("v"));
        audio.Update(1001); WaitFrame(video, 1000, 0); Assert.NotSame(held, video.GetFrame("v"));
    }

    [Fact]
    public void BackwardAudioSeekReturnsTheContinuousResampledWaveform()
    {
        var backend = ExternalMediaTests.RequireBackend();
        var asset = Assert.IsType<FfmpegAsset>(backend.Prepare(Fixture("long.avi")));
        long length = backend.Audio(asset).FrameCount;
        using var pcm = new FfmpegPcm(asset, length);
        const int target = 60 * 48000 + 123;
        var block = new float[8192];
        for (int remaining = target * 2; remaining > 0;) remaining -= pcm.Read(block, 0, Math.Min(block.Length, remaining));
        Assert.Equal(block.Length, pcm.Read(block, 0, block.Length));
        pcm.Seek(65 * 48000); pcm.Read(new float[512], 0, 512);
        var actual = new float[block.Length]; pcm.Seek(target); Assert.Equal(block.Length, pcm.Read(actual, 0, actual.Length));
        Assert.InRange(block.Zip(actual, (a, b) => Math.Abs(a - b)).Max(), 0, 1e-5f);
    }
}
