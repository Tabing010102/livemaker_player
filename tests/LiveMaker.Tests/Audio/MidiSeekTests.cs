using System.Buffers.Binary;
using System.Diagnostics;
using LiveMaker.Media.Audio;

namespace LiveMaker.Tests.Audio;

public sealed class MidiSeekTests
{
    [Fact]
    public async Task SeekChasesProgramControllersAndPitchButNeverRestartsEarlierNotes()
    {
        var font = DlsSoundFontTests.SyntheticFont();
        byte[] state = [0, 0xc0, 0, 0, 0xb0, 7, 80, 0, 0xb0, 10, 96, 0, 0xe0, 0, 80,
            0, 0xb0, 101, 0, 0, 0xb0, 100, 0, 0, 0xb0, 6, 12, 0, 0xb0, 64, 127];
        // One old sustained note at 0, then a new note at 6 s. Seek to 5 s must omit the old note.
        byte[] source = Midi([.. state, 0, 0x90, 48, 100, 0xad, 0, 0x90, 60, 100, 0x87, 0x40, 0x80, 60, 0, 0, 0xb0, 64, 0, 0x87, 0x40, 0xff, 0x2f, 0]);
        byte[] expectedMidi = Midi([.. state, 0x87, 0x40, 0x90, 60, 100, 0x87, 0x40, 0x80, 60, 0, 0, 0xb0, 64, 0, 0x87, 0x40, 0xff, 0x2f, 0]);
        var expected = MidiDecoder.DecodeWithSoundFont(expectedMidi, font, out _);
        using var reference = new AudioMixer(); reference.Play("m", expected);
        var output = new float[48000 * 2 * 2]; reference.Render(output);
        using var actual = new AudioMixer(); actual.Play("m", ProgressiveDecoders.Midi(source, () => font));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var watch = Stopwatch.StartNew();
            actual.Seek("m", TimeSpan.FromSeconds(5));
            Assert.True(await actual.WaitForBufferAsync("m", TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(2)));
            Assert.InRange(watch.Elapsed.TotalMilliseconds, 0, 500);
            var pcm = new float[output.Length];
            for (int offset = 0; offset < pcm.Length; offset += 2048)
            {
                int count = Math.Min(2048, pcm.Length - offset);
                double seconds = 5 + (offset + count) / 96000.0;
                Assert.True(await actual.WaitForBufferAsync("m", TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(2)));
                actual.Render(pcm.AsSpan(offset, count));
            }
            Assert.All(pcm.Take(96000), s => Assert.Equal(0, s));
            Assert.Equal(output, pcm);
            Assert.Equal(0, actual.UnderrunFrames);
        }
    }

    [Fact]
    public async Task FreshFarSeekDoesNotRenderTheSkippedDuration()
    {
        var font = DlsSoundFontTests.SyntheticFont();
        // 10 minutes, with the next note precisely at the seek destination (9 minutes).
        byte[] midi = Midi([0, 0xc0, 0, 0x9f, 0xd2, 0, 0x90, 60, 100, 0x83, 0xc2, 0, 0xff, 0x2f, 0]);
        using var mixer = new AudioMixer(); mixer.Play("m", ProgressiveDecoders.Midi(midi, () => font));
        var watch = Stopwatch.StartNew(); mixer.Seek("m", TimeSpan.FromSeconds(540));
        Assert.True(await mixer.WaitForBufferAsync("m", TimeSpan.FromSeconds(540.05), TimeSpan.FromSeconds(2)));
        Assert.InRange(watch.Elapsed.TotalMilliseconds, 0, 500);
        var pcm = new float[4096]; mixer.Render(pcm); Assert.True(pcm.Max(Math.Abs) > .001f);
    }

    private static byte[] Midi(byte[] track)
    {
        byte[] midi = [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 1, 224, .. "MTrk"u8, 0, 0, 0, 0, .. track];
        BinaryPrimitives.WriteInt32BigEndian(midi.AsSpan(18), track.Length); return midi;
    }
}
