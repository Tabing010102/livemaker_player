using LiveMaker.Media.Audio;
using LiveMaker.Tests.TestSupport;
using MeltySynth;

namespace LiveMaker.Tests.Audio;

public sealed class ProgressiveAudioTests
{
    [Fact]
    public void SnapshotPrerollReportsTheDecoderFailure()
    {
        var failure = new IOException("Audio device unavailable.");
        var source = new ProgressiveAudio(48000, 1, 4096, () => throw failure, warmStart: false);
        using var mixer = new AudioMixer(); mixer.Play("voice", source.ToClip());
        var error = Assert.Throws<InvalidOperationException>(mixer.PrimeVoices);
        Assert.Equal(failure.Message, error.Message); Assert.Same(failure, error.GetBaseException());
    }

    [Fact]
    public async Task PrefetchWakesForBlockLoopSeekAndCancelButNotForSubBlockCallbacks()
    {
        const int block = ProgressiveAudio.BlockFrames, end = block * 64;
        var source = new ProgressiveAudio(48000, 1, end, () => new SeekDecoder(), warmStart: false, nativeSeek: true);
        using var cursor = source.CreateCursor(); var timeout = TimeSpan.FromSeconds(5);
        void Ready(int page) => Assert.True(SpinWait.SpinUntil(() => cursor.IsReady(page * block), timeout));
        Ready(23); int before = cursor.PrefetchPasses;
        for (int i = 1; i < block; i++) cursor.Request(i, false, 0, end);
        await Task.Delay(75, TestContext.Current.CancellationToken); Assert.Equal(before, cursor.PrefetchPasses);
        cursor.Request(4 * block, false, 0, end); Ready(27); Assert.False(cursor.IsReady(0));
        cursor.Request(4 * block, true, block, 6 * block); Ready(1); Assert.False(cursor.IsReady(27 * block));
        cursor.Request(4 * block, true, 0, 6 * block); Ready(0);
        cursor.Seek(4 * block + 17); Ready(5); Assert.True(cursor.TrySample(4 * block + 17, 0, out var sample)); Assert.Equal(.25f, sample);
        cursor.Request(4 * block, false, 0, end); Ready(27);
        cursor.Dispose(); await cursor.Completion.WaitAsync(timeout, TestContext.Current.CancellationToken); Assert.Equal(0, source.ResidentBytes);
    }

    [Fact]
    public async Task PrefetchKeepsTheLastRequestDeliveredDuringDecode()
    {
        const int block = ProgressiveAudio.BlockFrames, end = 80 * block;
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var source = new ProgressiveAudio(48000, 1, end, () => new GateDecoder(entered, release), warmStart: false);
        using var cursor = source.CreateCursor(); var timeout = TimeSpan.FromSeconds(5);
        Assert.True(entered.Wait(timeout, TestContext.Current.CancellationToken));
        cursor.Request(2 * block, false, 0, end); cursor.Request(36 * block, false, 0, end);
        release.Set(); Assert.True(SpinWait.SpinUntil(() => cursor.IsReady(59 * block), timeout));
        Assert.False(cursor.IsReady(2 * block)); Assert.Equal(2, cursor.PrefetchPasses);
        cursor.Dispose(); await cursor.Completion.WaitAsync(timeout, TestContext.Current.CancellationToken);
    }

    private sealed class SeekDecoder : ISeekablePcmDecoder
    {
        private float marker;
        public void Seek(long frame) => marker = .25f;
        public int Read(float[] samples, int offset, int count) { samples.AsSpan(offset, count).Fill(marker); return count; }
        public void Dispose() { }
    }
    private sealed class GateDecoder(ManualResetEventSlim entered, ManualResetEventSlim release) : IPcmDecoder
    {
        public int Read(float[] samples, int offset, int count) { entered.Set(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException(); return count; }
        public void Dispose() { }
    }

    [Fact]
    public async Task AudioStatisticsChargeLiveWorkerPagesEvenAfterPausingWithoutATrim()
    {
        const int block = ProgressiveAudio.BlockFrames, retained = 317;
        var source = new ProgressiveAudio(48000, 1, 4 * block, () => new ConstantDecoder(), retainedSourceBytes: retained);
        var clip = source.ToClip();
        using var host = new MixerAudioHost(new AudioMixer(), budgetBytes: 0);
        host.LoadClip("voice", clip);
        Assert.Equal(block * sizeof(float) + retained, host.Statistics.Bytes);
        host.Play("voice", false, 0);
        host.SetPaused("voice", true, 0);
        Assert.True(await host.Mixer.WaitForBufferAsync("VOICE", TimeSpan.FromMilliseconds(260), TimeSpan.FromSeconds(10)));
        // Four resident blocks (one is the shared prefix), plus one worker scratch block.
        long size = 5L * block * sizeof(float) + retained;
        Assert.True(SpinWait.SpinUntil(() => clip.BudgetBytes == size, TimeSpan.FromSeconds(10)));
        var stats = host.Statistics;
        Assert.Equal(size, stats.Bytes); Assert.Equal(size, stats.PinnedBytes); Assert.Equal(0, stats.Evictions);
        host.Stop("voice"); Assert.Equal(0, host.Statistics.Bytes); Assert.Equal(0, host.Statistics.PinnedBytes);
    }

    [Fact]
    public async Task PublicClockRoundTripNeverWaitsForAnEvictedPreviousPage()
    {
        var source = new ProgressiveAudio(48000, 2, 60L * ProgressiveAudio.BlockFrames, () => new ConstantDecoder());
        using var mixer = new AudioMixer(); mixer.Play("m", source.ToClip());
        mixer.Render(new float[4 * ProgressiveAudio.BlockFrames * 2]);
        var position = mixer.GetState("m")!.Position;
        Assert.Equal(3_413_333, position.Ticks);
        // Page 26 is outside the initial 0..23 window: observing it proves the worker processed
        // the new 4..27 window and evicted page 3. No sleep or scheduling race establishes this.
        Assert.True(await mixer.WaitForBufferAsync("m", TimeSpan.FromTicks(22_186_667), TimeSpan.FromSeconds(30)));
        Assert.True(await mixer.WaitForBufferAsync("m", position, TimeSpan.Zero));
    }

    [Fact]
    public void UnavailablePcmKeepsClockPauseSeekAndFadeDeterministic()
    {
        using var release = new ManualResetEventSlim();
        var source = new ProgressiveAudio(48000, 2, 480000, () => new BlockedDecoder(release), warmStart: false);
        using var mixer = new AudioMixer();
        mixer.Play("a", source.ToClip(), new(FadeIn: TimeSpan.FromMilliseconds(10)));
        var output = new float[9600]; mixer.Render(output);
        Assert.All(output, s => Assert.Equal(0, s));
        Assert.Equal(4800, mixer.UnderrunFrames);
        Assert.Equal(TimeSpan.FromMilliseconds(100), mixer.GetState("a")!.Position);
        Assert.Equal(TimeSpan.FromSeconds(10), mixer.GetState("a")!.Duration);
        mixer.Pause("a"); mixer.Render(output);
        Assert.Equal(TimeSpan.FromMilliseconds(100), mixer.GetState("a")!.Position);
        mixer.Seek("a", TimeSpan.FromSeconds(4)); mixer.Stop("a", TimeSpan.FromMilliseconds(50));
        mixer.Render(output); Assert.True(mixer.GetState("a")!.Paused);
        mixer.Pause("a", false); mixer.Render(output);
        Assert.False(mixer.GetState("a")!.Playing);
        Assert.Equal(TimeSpan.FromMilliseconds(4050), mixer.GetState("a")!.Position);
        release.Set();
    }

    [Fact]
    public async Task IndependentVoicesRemainBoundedAndMatchWholeMidiThroughNormalLoopAndFade()
    {
        string? path = Environment.GetEnvironmentVariable("LM_SOUNDFONT");
        if (path is null || !File.Exists(path)) Assert.Skip("Set LM_SOUNDFONT.");
        byte[] midi = [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 1, 224,
            .. "MTrk"u8, 0, 0, 0, 0, 0x83, 0x60, 0xb0, 7, 100, 0, 0x90, 60, 100,
            0x83, 0x60, 0xb0, 111, 0, 0x83, 0x60, 0x80, 60, 0, 0, 0xff, 0x2f, 0];
        midi[21] = (byte)(midi.Length - 22);
        var font = new SoundFont(path);
        var whole = MidiDecoder.DecodeWithSoundFont(midi, font, out _);
        var stream = ProgressiveDecoders.Midi(midi, () => font);
        using var a = new AudioMixer(); using var b = new AudioMixer();
        a.Play("a", whole, new(true, .8f)); b.Play("a", stream, new(true, .8f));
        a.Play("b", whole, new(true, .1f)); b.Play("b", stream, new(true, .1f));
        foreach (int seek in new[] { 0 })
        {
            a.Seek("a", TimeSpan.FromMilliseconds(seek)); b.Seek("a", TimeSpan.FromMilliseconds(seek));
            for (int i = 0; i < 180; i++)
            {
                foreach (string name in new[] { "a", "b" })
                {
                    double position = b.GetState(name)!.Position.TotalMilliseconds;
                    for (int ahead = 0; ahead <= 24; ahead++)
                    {
                        double target = position + ahead;
                        if (target >= 1500) target = 500 + (target - 1500) % 1000;
                        Assert.True(await b.WaitForBufferAsync(name, TimeSpan.FromMilliseconds(target), TimeSpan.FromSeconds(10)), $"Not ready: seek={seek} block={i} name={name} pos={position} target={target}");
                    }
                }
                var x = new float[2048]; var y = new float[2048]; a.Render(x); b.Render(y);
                Assert.True(x.SequenceEqual(y), $"PCM differs at seek={seek}, block={i}, first={Enumerable.Range(0, x.Length).FirstOrDefault(n => x[n] != y[n], -1)}, underruns={b.UnderrunFrames}");
                Assert.Equal(a.GetState("a"), b.GetState("a"));
            }
        }
        a.Stop("a", TimeSpan.FromMilliseconds(30)); b.Stop("a", TimeSpan.FromMilliseconds(30));
        var expected = new float[4096]; var actual = new float[4096]; a.Render(expected); b.Render(actual); Assert.Equal(expected, actual);
        Assert.Equal(0, b.UnderrunFrames);
        Assert.InRange(stream.PcmBytes, 1, (2 * ProgressiveAudio.WindowBlocks + 3L) * ProgressiveAudio.BlockFrames * 8);
    }

    [Fact]
    public async Task VorbisSeekTailAndIndependentWindowAreBitExact()
    {
        string root = TestResources.SampleExtractDirectory;
        byte[] bytes = File.ReadAllBytes(Directory.GetFiles(root, "DS-ba12o.ogg", SearchOption.AllDirectories).Single());
        var whole = AudioDecoder.Decode(bytes); var stream = ProgressiveDecoders.Ogg(bytes);
        using var a = new AudioMixer(whole.SampleRate); using var b = new AudioMixer(whole.SampleRate);
        a.Play("v", whole); b.Play("v", stream);
        foreach (double ms in new[] { 0, 8000, 2000, whole.Duration.TotalMilliseconds - 100 })
        {
            var position = TimeSpan.FromMilliseconds(ms);
            a.Seek("v", position); b.Seek("v", position);
            Assert.True(await b.WaitForBufferAsync("v", position, TimeSpan.FromSeconds(10)));
            Assert.True(await b.WaitForBufferAsync("v", position + TimeSpan.FromMilliseconds(99), TimeSpan.FromSeconds(10)));
            var x = new float[8192]; var y = new float[8192]; a.Render(x); b.Render(y); Assert.Equal(x, y);
            Assert.Equal(a.GetState("v"), b.GetState("v"));
            Assert.InRange(stream.PcmBytes, 1, (ProgressiveAudio.WindowBlocks + 2L) * ProgressiveAudio.BlockFrames * 8);
        }
        Assert.Equal(0, b.UnderrunFrames);
    }

    private sealed class BlockedDecoder(ManualResetEventSlim release) : IPcmDecoder
    {
        public int Read(float[] samples, int offset, int count) { release.Wait(TimeSpan.FromSeconds(10)); return count; }
        public void Dispose() { }
    }
    private sealed class ConstantDecoder : IPcmDecoder
    {
        public int Read(float[] samples, int offset, int count) { samples.AsSpan(offset, count).Fill(.1f); return count; }
        public void Dispose() { }
    }
}
