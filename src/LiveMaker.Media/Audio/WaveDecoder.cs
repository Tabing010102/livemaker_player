using System.Buffers.Binary;

namespace LiveMaker.Media.Audio;

public sealed record WaveFormat(int Encoding, int Channels, int SampleRate, int BitsPerSample);

public static class WaveDecoder
{
    public static AudioClip Decode(ReadOnlySpan<byte> bytes) => Decode(bytes, out _);

    public static AudioClip Decode(ReadOnlySpan<byte> bytes, out WaveFormat format)
    {
        var layout = Inspect(bytes); format = layout.Format;
        var samples = new float[checked((int)(layout.Frames * format.Channels))];
        int index = 0;
        foreach (var chunk in layout.Chunks)
            for (int p = chunk.Offset; p < chunk.Offset + chunk.Length; p += format.BitsPerSample / 8)
                samples[index++] = Sample(bytes[p..], format);
        return AudioClip.TakeOwnership(format.SampleRate, format.Channels, samples);
    }

    public static AudioClip Open(byte[] bytes)
    {
        var layout = Inspect(bytes);
        return new ProgressiveAudio(layout.Format.SampleRate, layout.Format.Channels, layout.Frames, () => new WavePcm(bytes, layout)).ToClip();
    }
    private sealed record Layout(WaveFormat Format, (int Offset, int Length)[] Chunks, long Frames);
    private static Layout Inspect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 || !bytes[..4].SequenceEqual("RIFF"u8) || !bytes.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Expected RIFF WAVE.");
        long end = 8L + BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        if (end > bytes.Length || end < 12) throw new InvalidDataException("Truncated RIFF.");
        ReadOnlySpan<byte> fmt = default;
        var dataChunks = new List<(int Offset, int Length)>();
        for (int p = 12; p < end;)
        {
            if (p + 8L > end) throw new InvalidDataException("Truncated RIFF chunk.");
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(p + 4)..]);
            if (p + 8L + length > end) throw new InvalidDataException("Truncated RIFF payload.");
            if (bytes.Slice(p, 4).SequenceEqual("fmt "u8)) fmt = bytes.Slice(p + 8, (int)length);
            if (bytes.Slice(p, 4).SequenceEqual("data"u8)) dataChunks.Add((p + 8, (int)length));
            p = checked(p + 8 + (int)length + (int)(length & 1));
        }
        if (fmt.Length < 16 || dataChunks.Count == 0) throw new InvalidDataException("Missing WAVE format or data.");
        int code = U16(fmt, 0), channels = U16(fmt, 2), rate = BinaryPrimitives.ReadInt32LittleEndian(fmt[4..]);
        int align = U16(fmt, 12), bits = U16(fmt, 14);
        if (code == 0xfffe)
        {
            if (fmt.Length < 40 || U16(fmt, 16) < 22 || U16(fmt, 18) != bits ||
                !fmt.Slice(26, 14).SequenceEqual(new byte[] { 0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71 }))
                throw new NotSupportedException("Unsupported extensible WAVE format.");
            code = U16(fmt, 24);
        }
        if (channels is not (1 or 2) || rate is < 1 or > 384000 || align != channels * (bits / 8))
            throw new InvalidDataException("Invalid WAVE channel/sample layout.");
        if (!(code == 1 && bits is 8 or 16 or 24 or 32) && !(code == 3 && bits is 32 or 64))
            throw new NotSupportedException($"Unsupported WAVE encoding {code}, {bits} bits.");
        if (dataChunks.Any(c => c.Length % align != 0)) throw new InvalidDataException("Partial WAVE frame.");
        return new(new(code, channels, rate, bits), dataChunks.ToArray(), dataChunks.Sum(c => (long)c.Length) / align);
    }

    private static float Sample(ReadOnlySpan<byte> b, WaveFormat format)
    {
        float sample = (format.Encoding, format.BitsPerSample) switch
        {
            (1, 8) => (b[0] - 128) / 128f,
            (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(b) / 32768f,
            (1, 24) => ((b[0] << 8 | b[1] << 16 | b[2] << 24) >> 8) / 8388608f,
            (1, 32) => BinaryPrimitives.ReadInt32LittleEndian(b) / 2147483648f,
            (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(b),
            (3, 64) => (float)BinaryPrimitives.ReadDoubleLittleEndian(b),
            _ => throw new InvalidDataException()
        };
        if (!float.IsFinite(sample)) throw new InvalidDataException("Nonfinite WAVE sample.");
        return sample;
    }
    private sealed class WavePcm(byte[] bytes, Layout layout) : IPcmDecoder
    {
        private int chunk, offset;
        public int Read(float[] samples, int start, int count)
        {
            int wrote = 0, size = layout.Format.BitsPerSample / 8;
            while (wrote < count && chunk < layout.Chunks.Length)
            {
                var current = layout.Chunks[chunk];
                if (offset == current.Length) { offset = 0; chunk++; continue; }
                samples[start + wrote++] = Sample(bytes.AsSpan(current.Offset + offset), layout.Format); offset += size;
            }
            return wrote;
        }
        public void Dispose() { }
    }

    private static int U16(ReadOnlySpan<byte> bytes, int p) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[p..]);
}
