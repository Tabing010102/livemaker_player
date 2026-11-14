using LiveMaker.Media.Audio;
using MeltySynth;
using NVorbis;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Audio;

public sealed class AudioCacheParityTests
{
    [Fact]
    public void SharedSoundFontAndOwnedPcmMatchIndependentSynthesisThroughSeekLoopAndFade()
    {
        string? path = Environment.GetEnvironmentVariable("LM_SOUNDFONT");
        if (path is null || !File.Exists(path)) Assert.Skip("Set LM_SOUNDFONT to a SoundFont file.");
        byte[] midi = [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 1, 224,
            .. "MTrk"u8, 0, 0, 0, 0, 0x83, 0x60, 0xb0, 7, 100, 0, 0x90, 60, 100,
            0x83, 0x60, 0xb0, 111, 0, 0x83, 0x60, 0x80, 60, 0, 0, 0xff, 0x2f, 0];
        midi[21] = (byte)(midi.Length - 22);
        var referenceSamples = new float[144000];
        using (var memory = new MemoryStream(midi))
        {
            var sequencer = new MidiFileSequencer(new Synthesizer(path, 48000));
            sequencer.Play(new MidiFile(memory), false); sequencer.RenderInterleaved(referenceSamples);
        }
        var shared = new SoundFont(path);
        for (int pass = 0; pass < 2; pass++)
        {
            var optimized = MidiDecoder.DecodeWithSoundFont(midi, shared, out _);
            var reference = new AudioClip(48000, 2, referenceSamples, 24000);
            var a = new AudioMixer(); var b = new AudioMixer();
            a.Play("voice", reference, new(true, .8f)); b.Play("voice", optimized, new(true, .8f));
            foreach (int seekMs in new[] { 0, 1400, 500 })
            {
                a.Seek("voice", TimeSpan.FromMilliseconds(seekMs)); b.Seek("voice", TimeSpan.FromMilliseconds(seekMs));
                var expected = new float[100000]; var actual = new float[100000];
                a.Render(expected); b.Render(actual); Assert.Equal(expected, actual); Assert.Equal(a.GetState("voice"), b.GetState("voice"));
            }
            a.Stop("voice", TimeSpan.FromMilliseconds(250)); b.Stop("voice", TimeSpan.FromMilliseconds(250));
            var x = new float[48000]; var y = new float[48000]; a.Render(x); b.Render(y); Assert.Equal(x, y);
            Assert.Equal(a.GetState("voice"), b.GetState("voice"));
        }
    }

    [Fact]
    public void OwnedVorbisPcmIsBitExactAgainstIndependentIncrementalDecoder()
    {
        string root = TestResources.SampleExtractDirectory;
        foreach (string name in new[] { "DS-ba12o.ogg", "swing27.ogg" })
        {
            string path = Directory.GetFiles(root, name, SearchOption.AllDirectories).Single();
            using var decoded = File.OpenRead(path); var clip = OggDecoder.Decode(decoded, out var metadata);
            using var input = File.OpenRead(path); using var reader = new VorbisReader(input, false);
            var reference = new float[checked((int)(reader.TotalSamples * reader.Channels))];
            int offset = 0;
            while (offset < reference.Length)
            {
                int read = reader.ReadSamples(reference, offset, Math.Min(4096 * reader.Channels, reference.Length - offset));
                if (read == 0) break;
                offset += read;
            }
            Assert.Equal(metadata.PaddedFrames, (reference.Length - offset) / reader.Channels);
            var a = new AudioMixer(reader.SampleRate); var b = new AudioMixer(reader.SampleRate);
            a.Play("a", new(reader.SampleRate, reader.Channels, reference)); b.Play("b", clip);
            var x = new float[8192]; var y = new float[8192];
            for (long i = 0; i < clip.FrameCount; i += 4096) { a.Render(x); b.Render(y); Assert.Equal(x, y); }
        }
    }
}
