using LiveMaker.Media.Audio;
using LiveMaker.Core.Host;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Audio;

public sealed class AudioTests(ITestOutputHelper output)
{
    [Fact]
    public void ControlChangesPublishBeforeReturningIncludingRenameRemovalAndRestore()
    {
        using var mixer = new AudioMixer(1000);
        var clip = AudioClip.Silence(1000, 1000);
        mixer.Play("voice", clip, new(Volume: .25f));
        var state = new PlaybackState(TimeSpan.Zero, TimeSpan.FromSeconds(1), true, false, false, .25f);
        Assert.Equal(state, mixer.GetState("voice"));
        mixer.Pause("voice"); state = state with { Playing = false, Paused = true };
        Assert.Equal(state, mixer.GetState("voice"));
        mixer.Seek("voice", TimeSpan.FromMilliseconds(128)); state = state with { Position = TimeSpan.FromMilliseconds(128) };
        Assert.Equal(state, mixer.GetState("voice"));
        mixer.SetLoop("voice", true); state = state with { Looping = true };
        Assert.Equal(state, mixer.GetState("voice"));
        mixer.SetVolume("voice", .75f); state = state with { Volume = .75f };
        Assert.Equal(state, mixer.GetState("voice"));
        mixer.Pause("voice", false); state = state with { Playing = true, Paused = false };
        Assert.Equal(state, mixer.GetState("voice"));
        mixer.Play("tail", clip);
        mixer.Stop("voice", TimeSpan.FromMilliseconds(16), retiringName: "tail");
        Assert.Null(mixer.GetState("voice")); Assert.Equal(state, mixer.GetState("tail"));
        var saved = mixer.CaptureVoices();
        mixer.Stop("tail"); Assert.Equal(state with { Playing = false }, mixer.GetState("tail"));
        mixer.Remove("tail"); Assert.Null(mixer.GetState("tail"));
        mixer.RestoreVoices(saved, _ => clip); Assert.Equal(state, mixer.GetState("tail"));
        mixer.Render(new float[32]);
        Assert.Equal(state with { Playing = false, Position = TimeSpan.FromMilliseconds(144), Volume = 0 }, mixer.GetState("tail"));
    }

    [Fact]
    public async Task ConcurrentReadsSeeOneCompletedPhaseGainAndPlayState()
    {
        using var mixer = new AudioMixer(1000);
        var clip = AudioClip.Silence(1000, 1024);
        var options = new PlaybackOptions(FadeIn: clip.Duration);
        mixer.Play("voice", clip, options);
        using var started = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        var render = Task.Run(() =>
        {
            var samples = new float[2];
            do
            {
                for (int i = 0; i < 1024; i++)
                {
                    mixer.Render(samples);
                    if (i == 0) started.Set();
                }
                mixer.Play("voice", clip, options);
            } while (!done.IsSet);
        }, TestContext.Current.CancellationToken);
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            for (int i = 0; i < 50_000; i++)
            {
                var state = mixer.GetState("voice")!;
                // The ramp advances exactly 1/1024 per millisecond, including the last frame.
                Assert.Equal((float)(state.Position.TotalMilliseconds / 1024), state.Volume);
                Assert.Equal(state.Position < state.Duration, state.Playing);
                Assert.False(state.Paused);
            }
        }
        finally { done.Set(); await render; }
    }

    [Fact]
    public void RenderingAndReadingPublishedValuesAllocateNothingAfterWarmup()
    {
        using var mixer = new AudioMixer();
        mixer.Play("music", AudioClip.Silence(44100, 128), new(Loop: true));
        mixer.Play("voice", new(48000, 1, [0f, .125f]), new(Loop: true, FadeIn: TimeSpan.FromSeconds(1)));
        var buffer = new float[96];
        mixer.Render(buffer); _ = mixer.ReadState("voice");
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 512; i++) { mixer.Render(buffer); _ = mixer.ReadState("voice"); }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void SessionRestoresMixOrderFractionalPhaseAndRetiringEnvelope()
    {
        using var live = new AudioMixer(); using var cold = new AudioMixer();
        var clip = new AudioClip(44100, 1, Enumerable.Range(0, 1024).Select(i => (i % 11 - 5) / 16f).ToArray(), 4);
        live.Play("music", clip, new(true, .75f)); live.Play("voice", clip, new(true, .25f, TimeSpan.FromMilliseconds(40), -.3f));
        live.Stop("music", TimeSpan.FromMilliseconds(90), decibelFade: true, retiringName: "retiring");
        live.Render(new float[2050]); var saved = live.CaptureVoices(); Assert.Contains(saved, v => v.Phase % 48000 != 0);
        cold.Play("placeholder", clip); cold.Play("other", clip); cold.RestoreVoices(saved, _ => clip);
        Assert.Equal(saved, cold.CaptureVoices());
        var expected = new float[12000]; var actual = new float[12000]; live.Render(expected); cold.Render(actual);
        Assert.Equal(expected, actual); Assert.Equal(live.CaptureVoices(), cold.CaptureVoices());
    }
    [Fact]
    public void MixesStereoResamplesAndClampsAfterSumming()
    {
        var mixer = new AudioMixer(4);
        mixer.Play("a", new(2, 1, [0, 1]));
        mixer.Play("b", new(4, 2, [.1f, .2f, .1f, .2f, .1f, .2f, .1f, .2f]));
        var pcm = new float[8]; mixer.Render(pcm);
        Assert.Equal(new float[] { .1f, .2f, .6f, .7f, 1, 1, 1, 1 }, pcm);
        Assert.False(mixer.GetState("a")!.Playing);
        Assert.Equal(TimeSpan.FromSeconds(1), mixer.GetState("a")!.Position);
    }

    [Fact]
    public void MasterAudioScalesOutputMutesWithoutStoppingPlaybackAndRestoresSound()
    {
        using var mixer = new AudioMixer(4);
        var clip = new AudioClip(4, 1, [0.8f, 0.8f, 0.8f, 0.8f]);
        mixer.Play("music", clip, new(Loop: true));

        mixer.SetMasterAudio(50, false);
        var half = new float[2]; mixer.Render(half);
        Assert.Equal([0.4f, 0.4f], half);
        Assert.Equal(50, mixer.MasterVolume); Assert.False(mixer.Muted);
        Assert.Equal(TimeSpan.FromSeconds(.25), mixer.GetState("music")!.Position);
        Assert.Equal(1, mixer.GetState("music")!.Volume);

        mixer.SetMasterAudio(50, true);
        var silent = new float[] { 1, 1 }; mixer.Render(silent);
        Assert.Equal([0f, 0f], silent);
        Assert.True(mixer.Muted);
        Assert.Equal(TimeSpan.FromSeconds(.5), mixer.GetState("music")!.Position);

        mixer.SetMasterAudio(100, false);
        var restored = new float[2]; mixer.Render(restored);
        Assert.Equal([0.8f, 0.8f], restored);
        Assert.False(mixer.Muted); Assert.Equal(100, mixer.MasterVolume);
    }

    [Fact]
    public void MasterGainStartsAtTheLastPreferenceAndRampsOncePerStereoFrameAcrossBuffers()
    {
        using var mixer = new AudioMixer();
        mixer.Play("constant", new(48000, 1, Enumerable.Repeat(1f, 4800).ToArray()), new(Loop: true));
        mixer.SetMasterAudio(25, false);
        mixer.SetMasterAudio(100, true);
        mixer.Render(Span<float>.Empty);
        var first = new float[2]; mixer.Render(first);
        Assert.Equal([0f, 0f], first);

        Ramp(0, 100, false);
        Ramp(1, 50, false);
        Ramp(.5f, 50, true);
        var before = mixer.GetState("constant")!;
        var silence = new float[960]; silence.AsSpan().Fill(1); mixer.Render(silence);
        Assert.All(silence, s => Assert.Equal(0, s));
        Assert.Equal(before.Position + TimeSpan.FromMilliseconds(10), mixer.GetState("constant")!.Position);
        Assert.Equal(1, mixer.GetState("constant")!.Volume);
        Ramp(0, 100, false);

        void Ramp(float from, int volume, bool mute)
        {
            const int frames = 384;
            float to = mute ? 0 : volume / 100f;
            mixer.SetMasterAudio(volume, mute);
            var pcm = new float[(frames + 40) * 2];
            mixer.Render(pcm.AsSpan(0, 128)); mixer.Render(pcm.AsSpan(128, 480)); mixer.Render(pcm.AsSpan(608));
            float previous = from;
            for (int i = 0; i < frames; i++)
            {
                float sample = pcm[2 * i];
                Assert.Equal(sample, pcm[2 * i + 1]);
                Assert.True(to > from ? sample > previous : sample < previous);
                Assert.InRange(Math.Abs(sample - previous), 0, Math.Abs(to - from) / frames + 1e-7f);
                Assert.InRange(Math.Abs(from + (to - from) * (i + 1) / frames - sample), 0, 1e-7f);
                previous = sample;
            }
            Assert.All(pcm.Skip((frames - 1) * 2), s => Assert.Equal(to, s));
        }
    }

    [Fact]
    public void MasterRampRetargetsFromTheLastSampleAndDoesNotCancelVoiceFades()
    {
        using var mixer = new AudioMixer();
        mixer.Play("a", new(48000, 1, [1f]), new(Loop: true));
        mixer.SetMasterAudio(50, false);
        var pcm = new float[384]; mixer.Render(pcm);
        Assert.All(pcm, s => Assert.Equal(.5f, s));
        mixer.SetMasterAudio(100, false); mixer.Render(pcm); Assert.Equal(.75f, pcm[^1]);
        mixer.SetMasterAudio(100, true); mixer.Render(pcm);
        Assert.Equal(.75f - .75f / 384, pcm[0]); Assert.Equal(.375f, pcm[^1]);
        mixer.Render(pcm); Assert.Equal(0, pcm[^1]);
        mixer.Stop("a", TimeSpan.FromMilliseconds(8)); mixer.Render(pcm);
        Assert.Equal(.5f, mixer.GetState("a")!.Volume); Assert.All(pcm, s => Assert.Equal(0, s));
        mixer.Render(pcm); Assert.False(mixer.GetState("a")!.Playing);
    }

    [Fact]
    public void MasterAudioVolumeIsClampedWithoutChangingMuteStateOrVoiceGain()
    {
        using var mixer = new AudioMixer(4);
        mixer.Play("music", new AudioClip(4, 1, [1, 1]), new(Volume: .25f));
        mixer.SetMasterAudio(-20, false);
        Assert.Equal(0, mixer.MasterVolume); Assert.False(mixer.Muted);
        Assert.Equal(.25f, mixer.GetState("music")!.Volume);
        mixer.SetMasterAudio(200, true);
        Assert.Equal(100, mixer.MasterVolume); Assert.True(mixer.Muted);
    }

    [Fact]
    public void FadesPauseSeekAndLoopAreSampleAccurate()
    {
        var mixer = new AudioMixer(4);
        mixer.Play("a", new(4, 1, [1, 1, 1, 1], 2), new(true, 1, TimeSpan.FromSeconds(1)));
        var pcm = new float[8]; mixer.Render(pcm);
        Assert.Equal(new float[] { 0, 0, .25f, .25f, .5f, .5f, .75f, .75f }, pcm);
        Assert.Equal(TimeSpan.FromSeconds(.5), mixer.GetState("a")!.Position);
        mixer.Pause("a"); mixer.Render(pcm);
        Assert.All(pcm, x => Assert.Equal(0, x));
        Assert.Equal(TimeSpan.FromSeconds(.5), mixer.GetState("a")!.Position);
        mixer.Pause("a", false); mixer.Seek("a", TimeSpan.Zero);
        mixer.Stop("a", TimeSpan.FromSeconds(.5)); mixer.Render(pcm);
        Assert.Equal(new float[] { 1, 1, .5f, .5f, 0, 0, 0, 0 }, pcm);
        Assert.False(mixer.GetState("a")!.Playing);
    }

    [Fact]
    public void RationalPositionDoesNotDriftAndChunkingDoesNotChangeOutput()
    {
        var clip = new AudioClip(44100, 1, Enumerable.Range(0, 441).Select(i => i / 441f).ToArray(), 17);
        var a = new AudioMixer(); var b = new AudioMixer();
        a.Play("a", clip, new(true)); b.Play("a", clip, new(true));
        var large = new float[96000]; var small = new float[96000];
        a.Render(large);
        for (int i = 0; i < small.Length; i += 200) b.Render(small.AsSpan(i, 200));
        Assert.Equal(large, small);
        Assert.Equal(a.GetState("a"), b.GetState("a"));
        long frame = 17 + (44100 - 441) % (441 - 17);
        Assert.Equal((long)((Int128)frame * TimeSpan.TicksPerSecond / 44100), a.GetState("a")!.Position.Ticks);
    }

    [Fact]
    public void LoopInterpolationUsesLoopStartAndSaturationFollowsAllVoices()
    {
        var mixer = new AudioMixer(4);
        mixer.Play("a", new(2, 1, [0, .5f, 1], 1), new(true));
        var pcm = new float[16]; mixer.Render(pcm);
        Assert.Equal(new float[] { 0, .25f, .5f, .75f, 1, .75f, .5f, .75f }, pcm.Where((_, i) => i % 2 == 0));
        mixer.Remove("a");
        mixer.Play("positive", new(4, 1, [1])); mixer.Play("positive2", new(4, 1, [1])); mixer.Play("negative", new(4, 1, [-1]));
        mixer.Render(pcm.AsSpan(0, 2)); Assert.Equal(1, pcm[0]);
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(1, 16)]
    [InlineData(1, 24)]
    [InlineData(1, 32)]
    [InlineData(3, 32)]
    [InlineData(3, 64)]
    public void WaveSamplesCoverIntegerAndFloatEncodings(int encoding, int bits)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int size = bits / 8;
        writer.Write("RIFF"u8); writer.Write(36 + size * 2); writer.Write("WAVEfmt "u8); writer.Write(16);
        writer.Write((short)encoding); writer.Write((short)1); writer.Write(48000); writer.Write(48000 * size); writer.Write((short)size); writer.Write((short)bits);
        writer.Write("data"u8); writer.Write(size * 2);
        if (encoding == 3)
        {
            if (bits == 32) { writer.Write(-.75f); writer.Write(.25f); }
            else { writer.Write(-.75); writer.Write(.25); }
        }
        else
        {
            long negative = -(3L << (bits - 3)), positive = 1L << (bits - 3);
            if (bits == 8) { negative += 128; positive += 128; }
            foreach (long value in new[] { negative, positive }) for (int i = 0; i < size; i++) writer.Write((byte)(value >> (i * 8)));
        }
        foreach (var clip in new[] { WaveDecoder.Decode(stream.ToArray()), WaveDecoder.Open(stream.ToArray()) })
        {
            using var mixer = new AudioMixer(); mixer.Play("wave", clip);
            var pcm = new float[4]; mixer.Render(pcm);
            Assert.Equal(new float[] { -.75f, -.75f, .25f, .25f }, pcm);
        }
        Assert.Throws<InvalidDataException>(() => WaveDecoder.Decode(stream.ToArray().AsSpan(0, (int)stream.Length - 1)));
    }

    [Fact]
    public async Task ControlAndCallbackCanRunConcurrently()
    {
        var mixer = new AudioMixer();
        var clip = AudioClip.Silence(44100, 44100);
        var render = Task.Run(() => { var buffer = new float[960]; for (int i = 0; i < 1000; i++) mixer.Render(buffer); }, TestContext.Current.CancellationToken);
        for (int i = 0; i < 1000; i++) { mixer.Play("a", clip); mixer.Pause("a"); mixer.Seek("a", TimeSpan.Zero); mixer.Remove("a"); }
        await render;
    }

    [Fact]
    public void MidiTempoMapAndCc111WorkWithoutSoundFont()
    {
        // 480 PPQN: CC111 at 0.5s, tempo changes to 1s/quarter, ending at 1.5s.
        byte[] midi = [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 1, 224,
            .. "MTrk"u8, 0, 0, 0, 23, 0, 0x90, 60, 100, 0x83, 0x60, 0xb0, 111, 97,
            0, 0xff, 0x51, 3, 15, 66, 64, 0x83, 0x60, 0x80, 60, 0, 0, 0xff, 0x2f, 0];
        // Track byte count includes the final meta event.
        midi[21] = (byte)(midi.Length - 22);
        var clip = MidiDecoder.Decode(midi, null, out var meta);
        Assert.Equal(1.5, meta.Seconds);
        Assert.Equal(.5, Assert.Single(meta.LoopMarkers).Seconds);
        Assert.Equal(0, clip.LoopStartFrame);
        Assert.Equal(24000, MidiDecoder.Decode(midi, null, out _, loopPolicy: MidiLoopPolicy.FirstCc111).LoopStartFrame);
        Assert.Equal(0, AudioDuration.Read(midi).RepeatPositionMs);
        Assert.True(clip.IsSilent);
        var mixer = new AudioMixer(); mixer.Play("midi", clip);
        mixer.Render(new float[144000]);
        Assert.Equal(clip.Duration, mixer.GetState("midi")!.Position);
        Assert.False(mixer.GetState("midi")!.Playing);
    }

    [Fact]
    public void NativeMidiRepeatSkipsLeadingSilenceAndIgnoresCc111UnlessRequested()
    {
        byte[] midi = [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 1, 224,
            .. "MTrk"u8, 0, 0, 0, 0, 0x83, 0x60, 0xb0, 7, 100, 0, 0x90, 60, 100,
            0x83, 0x60, 0xb0, 111, 0, 0x83, 0x60, 0xb0, 111, 0, 0x83, 0x60, 0x80, 60, 0, 0, 0xff, 0x2f, 0];
        midi[21] = (byte)(midi.Length - 22);
        var clip = MidiDecoder.Decode(midi, null, out var info);
        Assert.Equal(.5, info.FirstEventSeconds); Assert.Equal(24000, clip.LoopStartFrame);
        Assert.Equal(0, MidiDecoder.Decode(midi, null, out _, loopPolicy: MidiLoopPolicy.WholeFile).LoopStartFrame);
        Assert.Equal(48000, MidiDecoder.Decode(midi, null, out _, loopPolicy: MidiLoopPolicy.FirstCc111).LoopStartFrame);
        Assert.Equal(72000, MidiDecoder.Decode(midi, null, out _, loopPolicy: MidiLoopPolicy.LastCc111).LoopStartFrame);
        var mixer = new AudioMixer(); mixer.Play("midi", clip, new(Loop: true)); mixer.Render(new float[192000]);
        Assert.Equal(TimeSpan.FromSeconds(.5), mixer.GetState("midi")!.Position);
        var headless = new HeadlessAudioHost(); headless.Load("midi", "test.mid", midi, 0); headless.Play("midi", true, 0);
        headless.SetRepeat("midi", true, 1000); headless.Update(2000);
        Assert.Equal(500, headless.GetPlayback("midi").PositionMs);
        midi[24] = 0x90;
        Assert.Equal(0, MidiDecoder.Decode(midi, null, out var inserted).LoopStartFrame); Assert.Equal(0, inserted.FirstEventSeconds);
        Assert.Equal(0, AudioDuration.Read(midi).RepeatPositionMs);
    }

    [Fact]
    public void AllOfficialWaveAndOggFilesDecode()
    {
        string root = TestResources.OfficialDirectory;
        var waves = Directory.GetFiles(root, "*.wav", SearchOption.AllDirectories);
        Assert.Equal(18, waves.Length);
        var formats = new HashSet<WaveFormat>();
        foreach (string path in waves) { var clip = WaveDecoder.Decode(File.ReadAllBytes(path), out var format); formats.Add(format); Assert.True(clip.FrameCount > 0); }
        Assert.All(formats, f => { Assert.Equal(1, f.Encoding); Assert.Equal(22050, f.SampleRate); Assert.Contains(f.BitsPerSample, new[] { 8, 16 }); });
        foreach (var format in formats) output.WriteLine(format.ToString());
        DecodeOggs(root, 11);
    }

    [Fact]
    public void AllSampleOggsAndMidiTimelinesDecode()
    {
        string root = TestResources.SampleExtractDirectory;
        DecodeOggs(root, 175);
        var files = Directory.GetFiles(root, "*.mid", SearchOption.AllDirectories);
        Assert.Equal(46, files.Length);
        int marked = 0, markers = 0;
        foreach (string path in files)
        {
            var clip = MidiDecoder.Decode(File.ReadAllBytes(path), null, out var info);
            Assert.True(clip.FrameCount > 0);
            Assert.InRange(Math.Abs(AudioDuration.Read(File.ReadAllBytes(path)).RepeatPositionMs - clip.LoopStartFrame * 1000.0 / clip.SampleRate), 0, .03);
            if (info.LoopMarkers.Count > 0) marked++;
            markers += info.LoopMarkers.Count;
            if (info.LoopMarkers.Count > 1) output.WriteLine($"{Path.GetFileName(path)}: {string.Join(", ", info.LoopMarkers)}");
        }
        Assert.Equal(43, marked); Assert.Equal(46, markers);
    }

    [Fact]
    public void SampleMidiSynthesizesWithConfiguredSoundFont()
    {
        string root = TestResources.SampleExtractDirectory;
        string? sf = Environment.GetEnvironmentVariable("LM_SOUNDFONT");
        if (sf is null || !File.Exists(sf)) Assert.Skip("Set LM_SOUNDFONT to a SoundFont file.");
        string path = Directory.GetFiles(root, "DS-ba04.mid", SearchOption.AllDirectories).Single();
        var clip = MidiDecoder.Decode(File.ReadAllBytes(path), sf, out _);
        var mixer = new AudioMixer(); mixer.Play("midi", clip);
        var pcm = new float[480000]; mixer.Render(pcm);
        Assert.Contains(pcm, s => Math.Abs(s) > .001);
        Assert.Equal(TimeSpan.FromSeconds(5), mixer.GetState("midi")!.Position);
    }

    private void DecodeOggs(string root, int expected)
    {
        var files = Directory.GetFiles(root, "*.ogg", SearchOption.AllDirectories);
        Assert.Equal(expected, files.Length);
        int tagged = 0;
        foreach (string path in files)
        {
            using var stream = File.OpenRead(path);
            var clip = OggDecoder.Decode(stream, out var info);
            if (info.PaddedFrames > 0) output.WriteLine($"{Path.GetRelativePath(root, path)}: padded {info.PaddedFrames} frames");
            Assert.True(clip.FrameCount > 0);
            Assert.Equal(info.Frames, clip.FrameCount);
            if (info.Tags.Keys.Any(k => k.Contains("LOOP", StringComparison.OrdinalIgnoreCase))) tagged++;
        }
        output.WriteLine($"OGG count={files.Length}, loop-tagged={tagged}");
    }
}
