using System.Buffers;
using System.Buffers.Binary;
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
    public async Task MutedMovieKeepsPresentingThroughSeekAndLoopAndResumesAtTheConsumedSample()
    {
        var bytes = File.ReadAllBytes(Path.Combine(TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA"), "movie.avi"));
        using var audio = new MixerAudioHost(new());
        using var video = new FfmpegVideoHost(ExternalMediaTests.RequireBackend(), audio);
        video.Load("v", "movie.avi", bytes, 0); video.Play("v", true, 0);
        var mixer = audio.Mixer;
        string voice = Assert.Single(mixer.CaptureVoices()).Name;
        async Task Ready(double ms) => Assert.True(await mixer.WaitForBufferAsync(voice, TimeSpan.FromMilliseconds(ms), TimeSpan.FromSeconds(10)));
        await Ready(300);
        var first = new float[9600]; mixer.Render(first);
        Assert.Contains(first, s => Math.Abs(s) > .01f);
        WaitFrame(video, 100, 34);
        var pixels = video.GetFrame("v", out long initial)!.Pixels.ToArray();

        mixer.SetMasterAudio(50, true);
        mixer.Render(new float[384 * 2]); // finish the 8 ms ramp
        audio.Load("new", "constant.wav", Vm.MediaHostTests.ConstantWave(), 108); audio.Play("new", true, 108);
        var silent = new float[192 * 96]; mixer.Render(silent);
        Assert.All(silent, s => Assert.Equal(0, s)); Assert.Equal(192, audio.GetPlayback("new").PositionMs);
        Assert.Equal(300, video.GetPlayback("v").PositionMs);
        WaitFrame(video, 300, 34);
        Assert.False(pixels.AsSpan().SequenceEqual(video.GetFrame("v", out long advanced)!.Pixels));
        Assert.True(advanced > initial);
        audio.Stop("new");

        video.Seek("v", 2950, 300); WaitFrame(video, 2950, 34);
        await Ready(2999); await Ready(100);
        mixer.Render(silent.AsSpan(0, 9600));
        Assert.All(silent, s => Assert.Equal(0, s)); Assert.Equal(50, video.GetPlayback("v").PositionMs);
        WaitFrame(video, 50, 34);
        mixer.SetMasterAudio(50, false);
        var resumed = new float[50 * 96]; mixer.Render(resumed);
        Assert.Equal(first.Skip(58 * 96).Select(s => s * .5f), resumed.Skip(8 * 96));
        Assert.Equal(100, video.GetPlayback("v").PositionMs); Assert.Equal(0, mixer.UnderrunFrames);
    }

    [Fact]
    public void StalledFirstReadYieldsToPresentationThenShowsTheRequestedSeek()
    {
        using var readable = new ManualResetEventSlim(true);
        using var source = new GatedBytes(Fixture("long.avi"), readable);
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        var messages = new List<string>();
        using var video = new FfmpegVideoHost(ExternalMediaTests.RequireBackend(), audio) { DebugDiagnostic = messages.Add };
        video.Load("v", "long.avi", source.Memory, 0);
        video.Seek("v", 60123, 0); // restore a position before the first paint
        readable.Reset(); // the probe succeeded; now the decode worker cannot read a single byte
        try
        {
            var clock = Stopwatch.StartNew();
            for (int tick = 0; tick < 10; tick++) Assert.Null(video.GetFrame("v"));
            Assert.InRange(clock.ElapsedMilliseconds, 0, 750); // one 100 ms grace period, with scheduling slack
            Assert.Single(messages);
        }
        finally { readable.Set(); }
        WaitFrame(video, 60123, 42);
    }

    private sealed class GatedBytes(byte[] bytes, ManualResetEventSlim readable) : MemoryManager<byte>
    {
        public override Span<byte> GetSpan()
        {
            if (!readable.Wait(TimeSpan.FromSeconds(5))) readable.Set(); // fail an unbounded wait without hanging the suite
            return bytes;
        }
        public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();
        public override void Unpin() => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { }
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
        // The first pull detects the wrap while holding the mailbox lock. The new seek cannot have
        // published yet, so this must still be the old picture, including its timestamp.
        Assert.InRange(wrap, 99, 101); double last = video.GetFramePositionMs("v");
        Assert.NotNull(video.GetFrame("v")); Assert.Equal(last, video.GetFramePositionMs("v"));
        double loop = WaitFrame(video, wrap, 42);
        Assert.Equal(prev.Seeks + 1, video.Statistics("v").Seeks); Assert.InRange(loop, 0, 500);
        log.Add($"loop_ms={loop:F3} clock_ms={wrap:F3} pts={video.GetFramePositionMs("v"):F3}");
        File.WriteAllLines(Path.Combine(TestArtifacts.DirectoryFor("media-timeline"), "timings.txt"), log);
    }

    [Fact]
    public async Task DrainedPictureReleasesItsWorkerWhileTheAudioTailPlaysAndCanSeekAgain()
    {
        var backend = ExternalMediaTests.RequireBackend();
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(backend, audio);
        // The fixture has 1 s of pictures and 5 s of PCM, but AVI declares only the video
        // duration (no audio duration). Declare the full timeline while leaving all packets intact.
        var bytes = Fixture("short-video.avi"); int strh = bytes.AsSpan().IndexOf("vids"u8);
        Assert.True(strh >= 0); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(strh + 32), 5 * 24); // dwLength at 24 fps
        video.Load("v", "short-video.avi", bytes, 0); video.Play("v", false, 0);
        WaitFrame(video, 0, 0); audio.Update(2000); WaitFrame(video, 1500, 650);
        var image = video.GetFrame("v", out long revision)!; var lastPixels = (byte[])image.Pixels.Clone();
        double pts = video.GetFramePositionMs("v"); var eof = video.Statistics("v");
        var worker = video.PictureWorker("v");
        await worker.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(video.GetPlayback("v").Playing);
        for (int time = 2010; time <= 4950; time += 10) { audio.Update(time); Assert.Same(image, video.GetFrame("v")); }
        Assert.Equal(eof, video.Statistics("v")); Assert.Equal(pts, video.GetFramePositionMs("v"));
        Assert.Same(worker, video.PictureWorker("v")); Assert.Equal(4950, video.GetPlayback("v").PositionMs);
        Assert.True(await audio.Mixer.WaitForBufferAsync("\x04VIDEO:V", TimeSpan.FromMilliseconds(4950), TimeSpan.FromSeconds(5)));
        var tail = new float[96]; audio.Mixer.Render(tail); Assert.Contains(tail, s => Math.Abs(s) > .01f);
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("media-timeline"), "eof.txt"), $"last_pts={pts:R} decoded={eof.Decoded} reads={eof.Reads} seeks={eof.Seeks}\n");
        video.Seek("v", 4000, 4950); Assert.Equal(pts, video.GetFramePositionMs("v")); Assert.Same(image, video.GetFrame("v"));
        Assert.True(SpinWait.SpinUntil(() => video.Statistics("v").Seeks > eof.Seeks, 5000));
        Assert.Same(image, video.GetFrame("v", out long sought)); Assert.True(sought > revision);
        Assert.Equal(pts, video.GetFramePositionMs("v")); Assert.Equal(lastPixels, image.Pixels);
        Assert.NotSame(worker, video.PictureWorker("v"));
    }

    [Fact]
    public async Task ReplayAndRepeatWrapResumeTheSameDisplayWithIncreasingRevisions()
    {
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(ExternalMediaTests.RequireBackend(), audio);
        video.Load("v", "vfr.mkv", Fixture("vfr.mkv"), 0); video.Play("v", false, 0);
        WaitFrame(video, 0, 0); var display = video.GetFrame("v", out long first)!; var firstPixels = (byte[])display.Pixels.Clone();
        audio.Update(2000); WaitFrame(video, 1960, 0);
        Assert.Same(display, video.GetFrame("v", out long end)); Assert.True(end > first);
        var worker = video.PictureWorker("v"); await worker.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var stopped = video.GetPlayback("v"); Assert.False(stopped.Playing); Assert.Equal(stopped.DurationMs, stopped.PositionMs);
        video.SetRepeat("v", true); Assert.Equal(stopped, video.GetPlayback("v"));
        Assert.Same(display, video.GetFrame("v", out long held)); Assert.Equal(end, held); Assert.Same(worker, video.PictureWorker("v"));

        video.Play("v", true, 2000); WaitFrame(video, 0, 0);
        Assert.Same(display, video.GetFrame("v", out long replay)); Assert.True(replay > end); Assert.Equal(firstPixels, display.Pixels);
        audio.Update(3970); WaitFrame(video, 1960, 0); // still 30 ms before the looping clock wraps
        var loopWorker = video.PictureWorker("v"); Assert.NotSame(worker, loopWorker); Assert.False(loopWorker.IsCompleted);
        video.SetRepeat("v", false); await loopWorker.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        video.SetRepeat("v", true); audio.Update(4100); WaitFrame(video, 100, 40);
        Assert.True(video.GetPlayback("v").Playing); Assert.NotSame(loopWorker, video.PictureWorker("v"));
        Assert.Same(display, video.GetFrame("v", out long wrapped)); Assert.True(wrapped > replay);
    }

    [Fact]
    public async Task ReplacementInvalidatesTheHeldDisplayAndDisposeWithdrawsAnUnreadFinalFrame()
    {
        var invalidated = new List<Core.Imaging.RgbaImage>();
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(ExternalMediaTests.RequireBackend(), audio) { ImageInvalidated = invalidated.Add };
        video.Load("v", "one.avi", Fixture("one.avi"), 0); video.Play("v", false, 0);
        WaitFrame(video, 0, 0); audio.Update(2000); WaitFrame(video, 1500, 650);
        var held = video.GetFrame("v")!; await video.PictureWorker("v").WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Empty(invalidated);
        video.Load("v", "vfr.mkv", Fixture("vfr.mkv"), 2000); video.Play("v", false, 2000);
        Assert.Same(held, Assert.Single(invalidated)); WaitFrame(video, 0, 0);
        var replacement = video.GetFrame("v", out long first)!; Assert.NotSame(held, replacement);
        long reads = video.Statistics("v").Reads; var pixels = (byte[])replacement.Pixels.Clone();
        audio.Update(4000); Assert.Same(replacement, video.GetFrame("v", out long pending)); Assert.Equal(first, pending);
        Assert.True(SpinWait.SpinUntil(() => video.Statistics("v").Reads > reads, 5000)); // final slot published, never copied
        var worker = video.PictureWorker("v"); Assert.False(worker.IsCompleted);
        video.Dispose(); Assert.True(worker.IsCompletedSuccessfully); Assert.Null(video.GetFrame("v"));
        Assert.Equal([held, replacement], invalidated); Assert.Equal(pixels, replacement.Pixels);
    }

    [Fact]
    public void VariableRateUsesLatestNonFuturePtsAcrossTheGap()
    {
        var backend = ExternalMediaTests.RequireBackend();
        using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(backend, audio);
        video.Load("v", "vfr.mkv", Fixture("vfr.mkv"), 0); video.Play("v", false, 0);
        audio.Update(500); WaitFrame(video, 360, 0); var held = video.GetFrame("v", out long revision);
        audio.Update(999); Assert.Same(held, video.GetFrame("v", out long inGap)); Assert.Equal(revision, inGap); Assert.Equal(360, video.GetFramePositionMs("v"));
        audio.Update(1001); WaitFrame(video, 1000, 0); Assert.Same(held, video.GetFrame("v", out long next)); Assert.True(next > inGap);
    }

    [Fact]
    public void DelayedUploadReadsOneCompleteRevisionWhileWorkerDecodesTheNext()
    {
        string media = TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA"), reference = TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA_REFERENCE");
        var backend = ExternalMediaTests.RequireBackend(); using var audio = new MixerAudioHost(new(), virtualClock: true);
        using var video = new FfmpegVideoHost(backend, audio);
        byte[] source = File.ReadAllBytes(Path.Combine(media, "movie.avi"));
        video.Load("v", "movie.avi", source, 0); video.Play("v", false, 0);
        var display = video.GetFrame("v", out long revision); Assert.NotNull(display);
        using var raw = File.OpenRead(Path.Combine(reference, "movie.avi.rgba")); // 30 fps
        var expected = new byte[display.Pixels.Length]; var upload = new byte[expected.Length]; int half = upload.Length / 2;
        raw.ReadExactly(expected); Assert.Equal(expected, display.Pixels);
        for (int i = 1; i <= 24; i++)
        {
            long reads = video.Statistics("v").Reads;
            audio.Update(i * 100); // request the next revision without publishing it to this display list yet
            Assert.Same(display, video.GetFrame("v", out long held)); Assert.Equal(revision, held);
            display.Pixels.AsSpan(0, half).CopyTo(upload);
            Assert.True(SpinWait.SpinUntil(() => video.Statistics("v").Reads > reads, 5000));
            display.Pixels.AsSpan(half).CopyTo(upload.AsSpan(half));
            Assert.Equal(expected, upload);
            Assert.Same(display, video.GetFrame("v", out revision)); Assert.True(revision > held);
            raw.Position = (long)i * 3 * expected.Length; raw.ReadExactly(expected); Assert.Equal(expected, display.Pixels);
        }
        video.Load("v", "replacement.avi", source, 2400);
        var replacement = video.GetFrame("v"); Assert.NotNull(replacement); Assert.NotSame(display, replacement);
        raw.Position = 0; raw.ReadExactly(expected); Assert.Equal(expected, replacement.Pixels);
        video.Stop("v"); Assert.Null(video.GetFrame("v"));
    }

    [Fact]
    public void SteadyStatePictureConversionAllocatesLessThanOneFrameAcross120Frames()
    {
        var asset = Assert.IsType<FfmpegAsset>(ExternalMediaTests.RequireBackend().Prepare(Fixture("long.avi")));
        using var picture = new FfmpegPicture(asset);
        var pixels = new byte[asset.Info.Width * asset.Info.Height * 4];
        void Read() { if (picture.ReadThrough(picture.NextMs, default) < 0) throw new EndOfStreamException(); picture.CopyPixels(pixels); }
        for (int i = 0; i < 4; i++) Read();
        long baseline = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) Read();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - baseline;
        Assert.InRange(allocated, 0, pixels.Length - 1);
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("media-timeline"), "frame-allocation.txt"), $"frameBytes={pixels.Length} frames=120 allocated={allocated}\n");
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
