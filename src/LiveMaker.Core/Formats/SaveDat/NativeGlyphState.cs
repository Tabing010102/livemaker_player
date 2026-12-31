using System.Text;

namespace LiveMaker.Core.Formats.SaveDat;

/// <summary>TWdPage VMT+12C/+130: page header followed by one opacity per real/variable source node.</summary>
public sealed record NativeGlyphPage(int ScrollY, int Row, int Column, bool Reported, string PendingEvents, int[] Opacity);
public static class NativeGlyphState
{
    /// <summary>Recover fully completed native pages without assuming identical font metrics on this host.</summary>
    public static IReadOnlyList<NativeGlyphPage> ReadCompleted(ReadOnlySpan<byte> bytes, int sourceStateCount, Encoding encoding)
    {
        var counts = new List<int>(); int position = 0, total = 0;
        while (position < bytes.Length)
        {
            if (bytes.Length - position < 17 || BitConverter.ToInt32(bytes[position..]) != 0 ||
                BitConverter.ToInt32(bytes[(position + 4)..]) < 1 || BitConverter.ToInt32(bytes[(position + 8)..]) != 0 ||
                bytes[position + 12] != 1 || BitConverter.ToInt32(bytes[(position + 13)..]) != 0)
                throw new InvalidDataException("Native text is not a fully completed, event-free page stream; exact row reconstruction is required.");
            position += 17; int count = 0;
            while (bytes.Length - position >= 4 && BitConverter.ToInt32(bytes[position..]) == 255) { position += 4; count++; }
            counts.Add(count); total += count;
        }
        if (total != sourceStateCount) throw new InvalidDataException($"Native text has {total} state nodes; source has {sourceStateCount}.");
        return Read(bytes, counts, encoding);
    }
    public static IReadOnlyList<NativeGlyphPage> Read(ReadOnlySpan<byte> bytes, IReadOnlyList<int> counts, Encoding encoding)
    {
        using var stream = new MemoryStream(bytes.ToArray()); using var reader = new BinaryReader(stream, encoding);
        var pages = new List<NativeGlyphPage>();
        try
        {
            foreach (int count in counts)
            {
                int y = reader.ReadInt32(), row = reader.ReadInt32(), column = reader.ReadInt32(); bool reported = reader.ReadByte() != 0;
                int length = reader.ReadInt32();
                if (length < 0 || length > stream.Length - stream.Position || count < 0 || count > (stream.Length - stream.Position - length) / 4)
                    throw new InvalidDataException("Native glyph state does not match the reconstructed pages.");
                string pending = Text.NativeStringBytes.Decode(reader.ReadBytes(length), encoding);
                var opacity = new int[count]; for (var i = 0; i < count; i++) opacity[i] = reader.ReadInt32();
                if (row < 0 || column < 0 || opacity.Any(a => a is < 0 or > 255)) throw new InvalidDataException($"Invalid native glyph cursor/opacity on page {pages.Count}, offset {stream.Position}, count {count}, row {row}, column {column}.");
                pages.Add(new(y, row, column, reported, pending, opacity));
            }
        }
        catch (EndOfStreamException ex) { throw new InvalidDataException("Truncated native glyph state.", ex); }
        if (stream.Position != stream.Length) throw new InvalidDataException($"Native glyph layout consumed {stream.Position} of {stream.Length} bytes.");
        return pages;
    }
    public static byte[] Write(IEnumerable<NativeGlyphPage> pages, Encoding encoding)
    {
        var legacy = Encoding.GetEncoding(encoding.CodePage, EncoderFallback.ReplacementFallback, DecoderFallback.ExceptionFallback);
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, encoding);
        foreach (var page in pages)
        {
            writer.Write(page.ScrollY); writer.Write(page.Row); writer.Write(page.Column); writer.Write(page.Reported);
            var pending = Text.NativeStringBytes.Original(page.PendingEvents, encoding) ?? legacy.GetBytes(page.PendingEvents);
            writer.Write(pending.Length); writer.Write(pending);
            foreach (int value in page.Opacity) writer.Write(value);
        }
        return stream.ToArray();
    }
}
