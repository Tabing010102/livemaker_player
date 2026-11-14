using System.Globalization;
using NVorbis;

namespace LiveMaker.Media.Audio;

public sealed record OggMetadata(int SampleRate, int Channels, long Frames, IReadOnlyDictionary<string, string[]> Tags, long PaddedFrames);

public static class OggDecoder
{
    public static AudioClip Decode(Stream stream, out OggMetadata metadata, bool useLoopTags = false)
    {
        using var reader = new VorbisReader(stream, closeOnDispose: false);
        if (reader.Channels is not (1 or 2)) throw new NotSupportedException("Only mono/stereo Vorbis is supported.");
        var tags = reader.Tags.All.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
        // TotalSamples is the per-channel PCM frame count in NVorbis 0.10.5.
        var samples = new float[checked((int)(reader.TotalSamples * reader.Channels))];
        int offset = 0, count;
        while (offset < samples.Length && (count = reader.ReadSamples(samples, offset, samples.Length - offset)) > 0) offset += count;
        // Some older encoders advertise a final granule beyond NVorbis's decoded tail.
        // Preserve the advertised timeline with silence, and expose the discrepancy.
        long paddedFrames = (samples.Length - offset) / reader.Channels;
        if (paddedFrames > 8192) throw new InvalidDataException("Vorbis PCM is more than one maximum block short of its timeline.");
        metadata = new(reader.SampleRate, reader.Channels, reader.TotalSamples, tags, paddedFrames);
        long start = 0, end = reader.TotalSamples;
        if (useLoopTags)
        {
            start = Tag("LOOPSTART") ?? 0;
            end = Tag("LOOPEND") ?? (Tag("LOOPLENGTH") is { } length ? checked(start + length) : end);
        }
        return AudioClip.TakeOwnership(reader.SampleRate, reader.Channels, samples, start, end);

        long? Tag(string name) => tags.TryGetValue(name, out var values) && values.Length > 0 &&
            long.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : null;
    }
}
