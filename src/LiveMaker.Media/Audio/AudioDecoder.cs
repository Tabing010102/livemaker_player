namespace LiveMaker.Media.Audio;

public static class AudioDecoder
{
    public static AudioClip Decode(byte[] bytes, string? soundFontPath = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.AsSpan().StartsWith("RIFF"u8)) return WaveDecoder.Decode(bytes);
        if (bytes.AsSpan().StartsWith("MThd"u8)) return MidiDecoder.Decode(bytes, soundFontPath, out _);
        if (bytes.AsSpan().StartsWith("OggS"u8))
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return OggDecoder.Decode(stream, out _);
        }
        throw new NotSupportedException("Expected WAV, OGG Vorbis or MIDI.");
    }
}
