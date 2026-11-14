using MeltySynth;
using NVorbis;

namespace LiveMaker.Media.Audio;

public static class ProgressiveDecoders
{
    public static AudioClip Midi(byte[] bytes, Func<SoundFont?> soundFont, bool warmStart = true)
    {
        var metadata = MidiDecoder.Inspect(bytes);
        const int rate = 48000;
        long frames = checked((long)Math.Ceiling(metadata.Seconds * rate));
        long loop = Math.Clamp((long)Math.Round(metadata.FirstEventSeconds * rate), 0, Math.Max(0, frames - 1));
        return new ProgressiveAudio(rate, 2, frames, () => new MidiPcm(bytes, soundFont()), warmStart).ToClip(loop);
    }

    public static AudioClip Ogg(byte[] bytes, bool useLoopTags = false)
    {
        using var reader = new VorbisReader(new MemoryStream(bytes, false), true);
        long start = 0, end = reader.TotalSamples;
        if (useLoopTags)
        {
            var tags = reader.Tags.All.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
            long? Tag(string key) => tags.TryGetValue(key, out var values) && values.Length > 0 &&
                long.TryParse(values[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long v) ? v : null;
            start = Tag("LOOPSTART") ?? 0;
            end = Tag("LOOPEND") ?? (Tag("LOOPLENGTH") is { } length ? checked(start + length) : end);
        }
        return new ProgressiveAudio(reader.SampleRate, reader.Channels, reader.TotalSamples, () => new VorbisPcm(bytes)).ToClip(start, end);
    }

    private sealed class VorbisPcm(byte[] bytes) : IPcmDecoder
    {
        private readonly VorbisReader reader = new(new MemoryStream(bytes, false), true);
        public int Read(float[] samples, int offset, int count) => reader.ReadSamples(samples, offset, count);
        public void Dispose() => reader.Dispose();
    }
    private sealed class MidiPcm : IPcmDecoder
    {
        private readonly MidiFileSequencer? sequencer;
        public MidiPcm(byte[] bytes, SoundFont? font)
        {
            if (font is null) return;
            sequencer = new(new Synthesizer(font, 48000));
            using var input = new MemoryStream(bytes, false);
            sequencer.Play(new MidiFile(input), false);
        }
        public int Read(float[] samples, int offset, int count)
        {
            if (sequencer is null) samples.AsSpan(offset, count).Clear();
            else sequencer.RenderInterleaved(samples.AsSpan(offset, count));
            return count;
        }
        public void Dispose() { }
    }
}
