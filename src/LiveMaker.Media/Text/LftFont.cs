using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Media.Text;

public sealed record LftGlyph(int Advance, int BearingX, int BearingY, RgbaImage? Image);

/// <summary>LivePixelFont v100: CP932 character directory and DWORD-aligned 8-bit coverage.</summary>
public sealed class LftFont
{
    private sealed record Glyph(int Width, int Height, int X, int Y, int Advance, int Offset);
    private readonly Dictionary<ushort, Glyph> glyphs = [];
    private readonly Dictionary<ushort, LftGlyph> rasterized = [];
    private readonly byte[] bitmaps;
    private readonly Encoding encoding;
    public string Name { get; }
    public int Height { get; }
    public int Ascent { get; }
    public int Descent { get; }
    public bool Bold { get; }
    public bool Italic { get; }
    public int GlyphCount => glyphs.Count;
    public long ResidentBytes => bitmaps.LongLength + rasterized.Values.Sum(g => g.Image?.Pixels.LongLength ?? 0);

    public LftFont(ReadOnlySpan<byte> bytes, Encoding encoding)
    {
        this.encoding = (Encoding)encoding.Clone(); this.encoding.EncoderFallback = EncoderFallback.ExceptionFallback;
        if (bytes.Length < 322 || !bytes[..14].SequenceEqual("LivePixelFont\0"u8)) throw new InvalidDataException("Missing LivePixelFont header.");
        if (U32(bytes, 14) != 100) throw new NotSupportedException("Only LivePixelFont v100 is supported.");
        int compressed = U32(bytes, 18), bitmapLength = U32(bytes, 22);
        var name = bytes.Slice(26, 64); int nul = name.IndexOf((byte)0);
        Name = encoding.GetString(nul < 0 ? name : name[..nul]);
        var metrics = bytes.Slice(90, 232);
        Height = U32(metrics, 0); Bold = (metrics[4] & 1) != 0; Italic = (metrics[4] & 2) != 0;
        int count = U32(metrics, 12); Ascent = I32(metrics, 24); Descent = I32(metrics, 28);
        if (Height is < 1 or > 4096 || count > 65535 || Ascent < 0 || Ascent > 8192 || Descent < 0 || Descent > 8192 ||
            322L + compressed + bitmapLength != bytes.Length) throw new InvalidDataException("Invalid LivePixelFont dimensions or body size.");
        bitmaps = bytes.Slice(322 + compressed, bitmapLength).ToArray();
        byte[] directory = new byte[checked(count * 18)];
        if (count > 0)
        {
            using var input = new MemoryStream(bytes.Slice(322, compressed).ToArray(), false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            zlib.ReadExactly(directory);
            if (zlib.ReadByte() != -1) throw new InvalidDataException("Excess LivePixelFont directory data.");
        }
        for (int i = 0; i < count; i++)
        {
            var record = directory.AsSpan(i * 18, 18);
            ushort key = U16(record, 0); int width = U16(record, 2), height = U16(record, 4), offset = U32(record, 14);
            int stride = (width + 3) & ~3;
            if (width > 4096 || height > 4096 || (long)offset + (long)stride * height > bitmaps.Length) throw new InvalidDataException("LivePixelFont glyph exceeds bitmap data.");
            if (!glyphs.TryAdd(key, new(width, height, I16(record, 6), I16(record, 8), U16(record, 10), offset))) throw new InvalidDataException("Duplicate LivePixelFont character.");
        }
    }
    public bool TryGlyph(Rune character, out LftGlyph glyph)
    {
        glyph = null!;
        Span<char> chars = stackalloc char[2]; int length = character.EncodeToUtf16(chars);
        Span<byte> bytes = stackalloc byte[8]; int count;
        try { count = encoding.GetBytes(chars[..length], bytes); }
        catch (EncoderFallbackException) { return false; }
        if (count is not (1 or 2)) return false;
        ushort key = count == 1 ? bytes[0] : (ushort)(bytes[0] << 8 | bytes[1]);
        if (rasterized.TryGetValue(key, out glyph!)) return true;
        if (!glyphs.TryGetValue(key, out var record)) return false;
        RgbaImage? image = null;
        if (record.Width > 0 && record.Height > 0)
        {
            byte[] rgba = new byte[checked(record.Width * record.Height * 4)];
            int stride = (record.Width + 3) & ~3;
            for (int y = 0; y < record.Height; y++)
                for (int x = 0; x < record.Width; x++)
                {
                    int p = (y * record.Width + x) * 4;
                    rgba[p] = rgba[p + 1] = rgba[p + 2] = 255;
                    // LivePixelFont stores the padded scanlines of an 8-bit bottom-up DIB.
                    rgba[p + 3] = bitmaps[record.Offset + (record.Height - 1 - y) * stride + x];
                }
            image = new(record.Width, record.Height, rgba);
        }
        rasterized[key] = glyph = new(record.Advance, record.X, record.Y, image); return true;
    }
    private static ushort U16(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt16LittleEndian(b[p..]);
    private static short I16(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadInt16LittleEndian(b[p..]);
    private static int U32(ReadOnlySpan<byte> b, int p) => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(b[p..]));
    private static int I32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadInt32LittleEndian(b[p..]);
}
