using System.Buffers.Binary;
using System.Text;

namespace LiveMaker.Media.Text;

public sealed record FontFamilyName(int Language, int NameId, string Value);

[Flags]
public enum FontCoverage { None = 0, Hiragana = 1, Katakana = 2, Han = 4, SimplifiedHan = 8, Zi = 16, TraditionalTi = 32, Hangul = 64, Latin = 128 }

public sealed record FontFaceInfo(int Index, int Offset, IReadOnlyList<string> Names, bool Bold, bool Italic)
{
    public FontFamilyName[] FamilyNames { get; init; } = [];
    public int Weight { get; init; } = 400;
    public bool Symbol { get; init; }
    public FontCoverage Coverage { get; init; }
}

/// <summary>Adapted from the Phase 0 spike. TTC table offsets are absolute within the collection.</summary>
public static class TtcSplitter
{
    private readonly record struct Table(uint Tag, int Offset, int Length, uint Checksum);
    private const uint Head = 0x68656164;

    public static IReadOnlyList<FontFaceInfo> Faces(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return Faces(stream);
    }

    /// <summary>Read only metadata and character maps; never load glyph outlines during indexing.</summary>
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
            string[] names = []; FontFamilyName[] families = []; int flags = 0, weight = 400;
            bool symbol = false; FontCoverage coverage = 0;
            for (int p = 0; p < directory.Length; p += 16)
            {
                uint tag = U32(directory, p);
                int start = checked((int)U32(directory, p + 8)), length = checked((int)U32(directory, p + 12));
                Check(start <= stream.Length - length, "Font table exceeds file.");
                if (tag == 0x6e616d65) (names, families) = Names(Read(start, length));
                if (tag == 0x4f532f32 && length >= 6) weight = U16(Read(start + 4L, 2), 0);
                if (tag == 0x4f532f32 && length >= 64) flags = U16(Read(start + 62L, 2), 0);
                if (tag == 0x636d6170) (coverage, symbol) = Cmap(Read(start, length));
            }
            result.Add(new(i, offset, names, (flags & 32) != 0, (flags & 1) != 0)
                { FamilyNames = families, Weight = weight, Symbol = symbol, Coverage = coverage });
        }
        return result;
    }

    private static (string[], FontFamilyName[]) Names(byte[] data)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var families = new HashSet<FontFamilyName>();
        int n = U16(data, 2), storage = U16(data, 4);
        for (int j = 0; j < n; j++)
        {
            int entry = 6 + j * 12, platform = U16(data, entry), name = U16(data, entry + 6);
            if (name is not (1 or 4 or 6 or 16) || platform is not (0 or 3)) continue;
            int start = storage + U16(data, entry + 10), length = U16(data, entry + 8);
            Check(start <= data.Length - length && length % 2 == 0, "Invalid sfnt name string.");
            string value = Encoding.BigEndianUnicode.GetString(data, start, length).TrimEnd('\0');
            if (value.Length == 0) continue;
            names.Add(value);
            if (name is 1 or 16) families.Add(new(U16(data, entry + 4), name, value));
        }
        return (names.ToArray(), families.ToArray());
    }

    private static readonly int[] ProbeCharacters = [0x3042, 0x30a2, 0x6f22, 0x6c49, 0x5b57, 0x9ad4, 0xac00, 0x41];

    private static (FontCoverage, bool) Cmap(byte[] table)
    {
        int count = U16(table, 2);
        FontCoverage found = 0; bool symbol = false, unicode = false;
        for (int i = 0; i < count; i++)
        {
            int record = 4 + 8 * i, platform = U16(table, record), encoding = U16(table, record + 2);
            if (platform == 0) unicode = true;
            if (platform != 3) continue;
            if (encoding == 0) symbol = true;
            if (encoding is not (1 or 10)) continue;
            unicode = true;
            int start = checked((int)U32(table, record + 4)), format = U16(table, start);
            if (format is not (4 or 12)) continue;
            int length = format == 4 ? U16(table, start + 2) : checked((int)U32(table, start + 4));
            Check(start <= table.Length - length, "Truncated cmap subtable.");
            var sub = table.AsSpan(start, length);
            for (int j = 0; j < ProbeCharacters.Length; j++)
                if (HasGlyph(sub, format, ProbeCharacters[j])) found |= (FontCoverage)(1 << j);
        }
        return (found, symbol && !unicode);
    }

    private static IEnumerable<(int Start, int Length, int Format)> LabelSubtables(byte[] cmap, bool symbol)
    {
        for (int i = 0, count = U16(cmap, 2); i < count; i++)
        {
            int record = 4 + 8 * i, platform = U16(cmap, record), encoding = U16(cmap, record + 2);
            bool use = symbol ? platform == 3 && encoding == 0 : platform == 0 || platform == 3 && encoding is 1 or 10;
            if (!use) continue;
            int start = checked((int)U32(cmap, record + 4));
            int format = U16(cmap, start);
            if (format is not (4 or 12)) continue;
            int length = format == 4 ? U16(cmap, start + 2) : checked((int)U32(cmap, start + 4));
            Check(length >= 16 && start <= cmap.Length - length, "Invalid cmap length.");
            yield return (start, length, format);
        }
    }

    /// <summary>Look up the Unicode scalar, including supplementary characters, in a raw format 4/12 cmap.</summary>
    public static bool HasUnicodeGlyph(byte[] cmap, Rune character) => LabelSubtables(cmap, symbol: false)
        .Any(s => HasGlyph(cmap.AsSpan(s.Start, s.Length), s.Format, character.Value));

    /// <summary>Mapped BMP code points from a Windows symbol cmap, in order (not GDI's synthesized ANSI aliases).</summary>
    public static IEnumerable<char> SymbolCharacters(byte[] cmap)
    {
        foreach (var (start, length, format) in LabelSubtables(cmap, symbol: true))
        {
            int n = format == 4 ? U16(cmap, start + 6) / 2 : checked((int)U32(cmap, start + 12));
            Check(n <= (length - 16) / (format == 4 ? 8 : 12), "Truncated symbol cmap ranges.");
            uint previous = 0;
            for (int j = 0; j < n; j++)
            {
                uint first = format == 4 ? U16(cmap, start + 16 + n * 2 + j * 2) : U32(cmap, start + 16 + j * 12);
                uint last = format == 4 ? U16(cmap, start + 14 + j * 2) : U32(cmap, start + 20 + j * 12);
                Check(first <= last && (j == 0 || first > previous), "Overlapping or unsorted symbol cmap ranges.");
                previous = last;
                for (uint cp = first; cp <= last && cp < 0xffff; cp++)
                    if (HasGlyph(cmap.AsSpan(start, length), format, (int)cp)) yield return (char)cp;
            }
            yield break;
        }
    }

    private static bool HasGlyph(ReadOnlySpan<byte> sub, int format, int cp)
    {
        if (format == 12)
        {
            Check(sub.Length >= 16, "Truncated cmap format 12 header.");
            int count = checked((int)BinaryPrimitives.ReadUInt32BigEndian(sub[12..]));
            Check(count <= (sub.Length - 16) / 12, "Truncated cmap groups.");
            int lo = 0, hi = count - 1;
            while (lo <= hi)
            {
                int mid = lo + (hi - lo) / 2;
                var group = sub[(16 + 12 * mid)..];
                uint start = BinaryPrimitives.ReadUInt32BigEndian(group);
                if (cp < start) hi = mid - 1;
                else if (cp > BinaryPrimitives.ReadUInt32BigEndian(group[4..])) lo = mid + 1;
                else return cp != start || BinaryPrimitives.ReadUInt32BigEndian(group[8..]) != 0;
            }
            return false;
        }
        Check(sub.Length >= 16, "Truncated cmap format 4 header.");
        int segments = BinaryPrimitives.ReadUInt16BigEndian(sub[6..]) / 2;
        Check(segments <= (sub.Length - 16) / 8, "Truncated cmap segments.");
        int left = 0, right = segments;
        while (left < right)
        {
            int mid = (left + right) / 2;
            if (BinaryPrimitives.ReadUInt16BigEndian(sub[(14 + 2 * mid)..]) < cp) left = mid + 1; else right = mid;
        }
        if (left == segments) return false;
        int pos = 16 + segments * 2 + 2 * left, first = BinaryPrimitives.ReadUInt16BigEndian(sub[pos..]);
        if (cp < first) return false;
        int delta = BinaryPrimitives.ReadInt16BigEndian(sub[(pos + segments * 2)..]);
        int rangePos = pos + segments * 4, range = BinaryPrimitives.ReadUInt16BigEndian(sub[rangePos..]);
        if (range == 0) return (ushort)(cp + delta) != 0;
        int glyphPos = rangePos + range + (cp - first) * 2;
        Check(glyphPos <= sub.Length - 2, "Invalid cmap glyph offset.");
        int glyph = BinaryPrimitives.ReadUInt16BigEndian(sub[glyphPos..]);
        return glyph != 0 && (ushort)(glyph + delta) != 0;
    }

    private static int FaceOffset(ReadOnlySpan<byte> source, int faceIndex)
    {
        bool collection = U32(source, 0) == 0x74746366;
        uint count = collection ? U32(source, 8) : 1;
        Check(!collection || count is > 0 and < 1000 && count <= (source.Length - 12) / 4, "Invalid TTC directory.");
        if ((uint)faceIndex >= count) throw new ArgumentOutOfRangeException(nameof(faceIndex));
        uint start = collection ? U32(source, 12 + faceIndex * 4) : 0;
        Check(start <= source.Length - 12, "Truncated sfnt header."); int offset = (int)start;
        Check(U32(source, offset) is 0x00010000 or 0x4f54544f or 0x74727565, "Unsupported sfnt signature.");
        return offset;
    }

    public static byte[] Extract(byte[] source, int faceIndex) => Extract(source.AsSpan(), faceIndex);

    internal static byte[] Extract(ReadOnlySpan<byte> source, int faceIndex)
    {
        int offset = FaceOffset(source, faceIndex);
        // Digital signatures are invalid after repackaging.
        var tables = Tables(source, offset).Where(t => t.Tag != 0x44534947).OrderBy(t => t.Tag).ToArray();
        Check(tables.Length > 0, "Missing sfnt tables.");
        int start = checked(12 + tables.Length * 16);
        var result = new byte[checked(start + tables.Sum(t => Align4(t.Length)))];
        W32(result, 0, U32(source, offset)); W16(result, 4, tables.Length);
        int log = (int)Math.Log2(tables.Length);
        W16(result, 6, (1 << log) * 16); W16(result, 8, log);
        W16(result, 10, tables.Length * 16 - (1 << log) * 16);
        int head = -1;
        for (int i = 0; i < tables.Length; i++)
        {
            var table = tables[i];
            source.Slice(table.Offset, table.Length).CopyTo(result.AsSpan(start));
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

    public static void Validate(byte[] font) => Validate(font.AsSpan());

    internal static void Validate(ReadOnlySpan<byte> font)
    {
        Check(font.Length % 4 == 0 && Sum(font) == 0xb1b0afba, "Invalid whole-font checksum.");
        foreach (var table in Tables(font, 0))
        {
            int padded = Align4(table.Length);
            Check(table.Offset % 4 == 0 && padded <= font.Length - table.Offset, "Unaligned or truncated table.");
            var data = font.Slice(table.Offset, padded);
            uint sum = Sum(data);
            if (table.Tag == Head) sum = unchecked(sum - U32(data, 8)); // checkSumAdjustment is treated as zero.
            Check(sum == table.Checksum, "Invalid table checksum.");
        }
    }

    internal readonly record struct FaceTables(int Offset, int UnitsPerEm, int WinAscent, int WinDescent)
    {
        internal ScriptFontCell DesignCell(int height) => WinAscent + WinDescent == 0 ? new(height, height) :
            new(Math.Max(1, MathF.Round(height * (float)UnitsPerEm / (WinAscent + WinDescent))), MathF.Round(height * (float)WinAscent / (WinAscent + WinDescent)));
    }

    // Validate against the view actually passed to stb, even on a metadata-index hit. Do not read
    // every outline merely to checksum it: Extract checks the checksums of its *own repacked output*.
    internal static FaceTables ReadFace(ReadOnlySpan<byte> bytes, int faceIndex)
    {
        int offset = FaceOffset(bytes, faceIndex);
        var tables = Tables(bytes, offset);
        ReadOnlySpan<byte> head = Field(bytes, tables, Head, 54), hhea = Field(bytes, tables, 0x68686561, 36);
        int em = U16(head, 18), glyphs = U16(Field(bytes, tables, 0x6d617870, 6), 4), metrics = U16(hhea, 34);
        Check(em > 0 && metrics > 0 && metrics <= glyphs, "Invalid sfnt metrics.");
        _ = Field(bytes, tables, 0x686d7478, metrics * 4 + (glyphs - metrics) * 2); // hmtx
        var cmap = Field(bytes, tables, 0x636d6170, 4); // stb's chosen Unicode cmap may differ from the catalog's probes.
        int records = U16(cmap, 2);
        Check(records <= (cmap.Length - 4) / 8, "Truncated cmap records.");
        uint? selected = null;
        for (int i = 0; i < records; i++)
        {
            int p = 4 + 8 * i;
            if (U16(cmap, p) == 0 || U16(cmap, p) == 3 && U16(cmap, p + 2) is 1 or 10)
                selected = U32(cmap, p + 4); // stb uses the last matching record, including platform 0.
        }
        CheckCmap(cmap, selected ?? throw new InvalidDataException("Font has no Unicode cmap."));
        if (tables.FirstOrDefault(t => t.Tag == 0x676c7966) is { Tag: not 0 } glyf)
        {
            int format = U16(head, 50); Check(format <= 1, "Invalid loca format.");
            var loca = Field(bytes, tables, 0x6c6f6361, (glyphs + 1) * (format == 0 ? 2 : 4));
            uint previous = 0;
            for (int i = 0; i <= glyphs; i++)
            {
                uint end = format == 0 ? 2u * U16(loca, i * 2) : U32(loca, i * 4);
                Check(end >= previous && end <= glyf.Length && (i == 0 || end == previous || end - previous >= 10), "Invalid glyph range.");
                previous = end;
            }
        }
        else
        {
            var cff = Field(bytes, tables, 0x43464620, 4);
            Check(cff[0] == 1 && cff[2] >= 4 && cff[2] <= cff.Length && cff[3] is >= 1 and <= 4, "Invalid CFF header.");
        }
        int asc = em, desc = 0;
        if (tables.FirstOrDefault(t => t.Tag == 0x4f532f32) is { Length: >= 78 } os2)
        { asc = U16(bytes, os2.Offset + 74); desc = U16(bytes, os2.Offset + 76); }
        return new(offset, em, asc, desc);
    }

    private static void CheckCmap(ReadOnlySpan<byte> cmap, uint offset)
    {
        Check(offset <= cmap.Length - 2, "Invalid cmap offset.");
        var sub = cmap[(int)offset..];
        int format = U16(sub, 0);
        if (format is 0 or 4 or 6 or 12 or 13) // cmap formats read by stbtt_FindGlyphIndex
        {
            uint length = format >= 12 ? U32(sub, 4) : U16(sub, 2);
            Check(length <= sub.Length, "Truncated Unicode cmap.");
            sub = sub[..(int)length];
            if (format == 0) Check(length >= 6, "Truncated byte cmap.");
            else if (format == 6) Check(10 + U16(sub, 8) * 2 <= length, "Truncated trimmed cmap.");
            else if (format >= 12) Check(length >= 16 && U32(sub, 12) <= (length - 16) / 12, "Truncated cmap groups.");
            else
            {
                int segments = U16(sub, 6) / 2;
                Check(segments > 0 && 16 + 8 * segments <= length && U16(sub, 12 + 2 * segments) == 65535, "Truncated cmap segments.");
                int power = 1 << (int)Math.Log2(segments);
                Check(U16(sub, 8) == 2 * power && U16(sub, 10) == (int)Math.Log2(power) && U16(sub, 12) == 2 * (segments - power), "Invalid cmap search range.");
                for (int i = 0; i < segments; i++)
                {
                    int end = U16(sub, 14 + i * 2), start = U16(sub, 16 + (segments + i) * 2);
                    int p = 16 + (3 * segments + i) * 2, range = U16(sub, p);
                    Check(start <= end && (range == 0 || p + range + (end - start) * 2 <= sub.Length - 2), "Invalid cmap glyph range.");
                }
            }
        }
    }

    private static ReadOnlySpan<byte> Field(ReadOnlySpan<byte> bytes, Table[] tables, uint tag, int minimum)
    {
        foreach (var t in tables) if (t.Tag == tag)
        {
            if (t.Length < minimum) break;
            return bytes.Slice(t.Offset, t.Length);
        }
        throw new InvalidDataException($"Missing or truncated sfnt table {tag:X8}.");
    }

    private static Table[] Tables(ReadOnlySpan<byte> bytes, int offset)
    {
        Check(offset >= 0 && offset <= bytes.Length - 12, "Truncated sfnt header.");
        int count = U16(bytes, offset + 4);
        Check(count > 0 && count <= (bytes.Length - offset - 12) / 16, "Invalid sfnt table directory.");
        var tables = new Table[count];
        for (int i = 0; i < count; i++)
        {
            int entry = offset + 12 + 16 * i;
            uint start = U32(bytes, entry + 8), length = U32(bytes, entry + 12);
            Check(start <= bytes.Length && length <= bytes.Length - start, "Font table exceeds file.");
            tables[i] = new(U32(bytes, entry), (int)start, (int)length, U32(bytes, entry + 4));
        }
        return tables;
    }

    private static void Check(bool valid, string message) { if (!valid) throw new InvalidDataException(message); }
    private static int Align4(int value) => checked(value + 3) & ~3;
    private static ushort U16(ReadOnlySpan<byte> b, int p) { Check(p >= 0 && p <= b.Length - 2, "Truncated sfnt field."); return BinaryPrimitives.ReadUInt16BigEndian(b[p..]); }
    private static uint U32(ReadOnlySpan<byte> b, int p) { Check(p >= 0 && p <= b.Length - 4, "Truncated sfnt field."); return BinaryPrimitives.ReadUInt32BigEndian(b[p..]); }
    private static void W16(byte[] b, int p, int value) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(p), checked((ushort)value));
    private static void W32(byte[] b, int p, uint value) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(p), value);
    private static uint Sum(ReadOnlySpan<byte> bytes)
    {
        uint sum = 0;
        for (int i = 0; i < bytes.Length; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(bytes[i..]));
        return sum;
    }
}
