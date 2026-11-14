using System.Buffers.Binary;
using System.Text;

namespace LiveMaker.Media.Text;

public sealed record FontFaceInfo(int Index, int Offset, IReadOnlyList<string> Names, bool Bold, bool Italic);

/// <summary>Adapted from the Phase 0 spike. TTC table offsets are absolute within the collection.</summary>
public static class TtcSplitter
{
    private sealed record Table(uint Tag, int Offset, int Length);
    private const uint Head = 0x68656164;

    public static IReadOnlyList<FontFaceInfo> Faces(byte[] bytes)
    {
        bool collection = U32(bytes, 0) == 0x74746366;
        int count = collection ? checked((int)U32(bytes, 8)) : 1;
        Check(count is > 0 and < 1000, "Invalid font face count.");
        var result = new List<FontFaceInfo>();
        for (int i = 0; i < count; i++)
        {
            int offset = collection ? checked((int)U32(bytes, 12 + i * 4)) : 0;
            uint signature = U32(bytes, offset);
            Check(signature is 0x00010000 or 0x4f54544f or 0x74727565, "Unsupported sfnt signature.");
            var tables = Tables(bytes, offset).ToArray();
            var nameTable = tables.FirstOrDefault(t => t.Tag == 0x6e616d65);
            var names = nameTable is null ? [] : Names(bytes.AsSpan(nameTable.Offset, nameTable.Length).ToArray());
            var os2 = tables.FirstOrDefault(t => t.Tag == 0x4f532f32);
            int flags = os2 is { Length: >= 64 } ? U16(bytes, os2.Offset + 62) : 0;
            result.Add(new(i, offset, names, (flags & 32) != 0, (flags & 1) != 0));
        }
        return result;
    }

    /// <summary>Read only sfnt directories, names and style flags; never allocate glyph tables during indexing.</summary>
    public static IReadOnlyList<FontFaceInfo> Faces(Stream stream)
    {
        byte[] Read(long offset, int count)
        {
            Check(offset >= 0 && count >= 0 && offset <= stream.Length - count, "Font table exceeds file.");
            var bytes = new byte[count]; stream.Position = offset; stream.ReadExactly(bytes); return bytes;
        }
        var header = Read(0, 12);
        bool collection = U32(header, 0) == 0x74746366;
        int count = collection ? checked((int)U32(header, 8)) : 1;
        Check(count is > 0 and < 1000, "Invalid font face count.");
        var offsets = collection ? Read(12, count * 4) : [];
        var result = new List<FontFaceInfo>();
        for (int i = 0; i < count; i++)
        {
            int offset = collection ? checked((int)U32(offsets, i * 4)) : 0;
            var face = Read(offset, 12);
            Check(U32(face, 0) is 0x00010000 or 0x4f54544f or 0x74727565, "Unsupported sfnt signature.");
            var directory = Read(offset + 12L, U16(face, 4) * 16);
            string[] names = []; int flags = 0;
            for (int p = 0; p < directory.Length; p += 16)
            {
                uint tag = U32(directory, p);
                int start = checked((int)U32(directory, p + 8)), length = checked((int)U32(directory, p + 12));
                Check(start <= stream.Length - length, "Font table exceeds file.");
                if (tag == 0x6e616d65) names = Names(Read(start, length));
                if (tag == 0x4f532f32 && length >= 64) flags = U16(Read(start + 62L, 2), 0);
            }
            result.Add(new(i, offset, names, (flags & 32) != 0, (flags & 1) != 0));
        }
        return result;
    }

    private static string[] Names(byte[] data)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int n = U16(data, 2), storage = U16(data, 4);
        for (int j = 0; j < n; j++)
        {
            int entry = 6 + j * 12, platform = U16(data, entry), name = U16(data, entry + 6);
            if (name is not (1 or 4 or 6 or 16) || platform is not (0 or 3)) continue;
            int start = storage + U16(data, entry + 10), length = U16(data, entry + 8);
            Check(start <= data.Length - length && length % 2 == 0, "Invalid sfnt name string.");
            string value = Encoding.BigEndianUnicode.GetString(data, start, length).TrimEnd('\0');
            if (value.Length > 0) names.Add(value);
        }
        return names.ToArray();
    }

    public static byte[] Extract(byte[] source, int faceIndex)
    {
        var faces = Faces(source);
        if ((uint)faceIndex >= faces.Count) throw new ArgumentOutOfRangeException(nameof(faceIndex));
        var face = faces[faceIndex];
        // Digital signatures are invalid after repackaging.
        var tables = Tables(source, face.Offset).Where(t => t.Tag != 0x44534947).OrderBy(t => t.Tag).ToArray();
        Check(tables.Length > 0, "Missing sfnt tables.");
        int start = checked(12 + tables.Length * 16);
        var result = new byte[checked(start + tables.Sum(t => Align4(t.Length)))];
        W32(result, 0, U32(source, face.Offset)); W16(result, 4, tables.Length);
        int log = (int)Math.Log2(tables.Length);
        W16(result, 6, (1 << log) * 16); W16(result, 8, log);
        W16(result, 10, tables.Length * 16 - (1 << log) * 16);
        int head = -1;
        for (int i = 0; i < tables.Length; i++)
        {
            var table = tables[i];
            source.AsSpan(table.Offset, table.Length).CopyTo(result.AsSpan(start));
            if (table.Tag == Head) { Check(table.Length >= 12, "Truncated head table."); head = start; W32(result, head + 8, 0); }
            int entry = 12 + 16 * i;
            W32(result, entry, table.Tag); W32(result, entry + 4, Sum(result.AsSpan(start, Align4(table.Length))));
            W32(result, entry + 8, (uint)start); W32(result, entry + 12, (uint)table.Length);
            start += Align4(table.Length);
        }
        Check(head >= 0, "Missing head table.");
        W32(result, head + 8, unchecked(0xb1b0afba - Sum(result)));
        Validate(result);
        return result;
    }

    public static void Validate(byte[] font)
    {
        Check(font.Length % 4 == 0 && Sum(font) == 0xb1b0afba, "Invalid whole-font checksum.");
        int index = 0;
        foreach (var table in Tables(font, 0))
        {
            Check(table.Offset % 4 == 0, "Unaligned table.");
            var data = font.AsSpan(table.Offset, Align4(table.Length)).ToArray();
            if (table.Tag == Head) W32(data, 8, 0);
            Check(Sum(data) == U32(font, 12 + index++ * 16 + 4), "Invalid table checksum.");
        }
    }

    private static IEnumerable<Table> Tables(byte[] bytes, int offset)
    {
        int count = U16(bytes, offset + 4);
        for (int i = 0; i < count; i++)
        {
            int entry = checked(offset + 12 + 16 * i), start = checked((int)U32(bytes, entry + 8)), length = checked((int)U32(bytes, entry + 12));
            Check(start <= bytes.Length - length, "Font table exceeds file.");
            yield return new(U32(bytes, entry), start, length);
        }
    }

    private static void Check(bool valid, string message) { if (!valid) throw new InvalidDataException(message); }
    private static int Align4(int value) => checked(value + 3) & ~3;
    private static ushort U16(byte[] b, int p) { Check(p >= 0 && p <= b.Length - 2, "Truncated sfnt field."); return BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p)); }
    private static uint U32(byte[] b, int p) { Check(p >= 0 && p <= b.Length - 4, "Truncated sfnt field."); return BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(p)); }
    private static void W16(byte[] b, int p, int value) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(p), checked((ushort)value));
    private static void W32(byte[] b, int p, uint value) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(p), value);
    private static uint Sum(ReadOnlySpan<byte> bytes)
    {
        uint sum = 0;
        for (int i = 0; i < bytes.Length; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(bytes[i..]));
        return sum;
    }
}
