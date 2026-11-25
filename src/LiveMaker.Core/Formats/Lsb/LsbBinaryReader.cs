using System.Buffers.Binary;
using System.Text;

namespace LiveMaker.Core.Formats.Lsb;

internal sealed class LsbBinaryReader(ReadOnlyMemory<byte> data, Encoding encoding, bool unicodeCharacters = false, bool saveStrings = false)
{
    public int Position { get; private set; }
    public int Remaining => data.Length - Position;
    public Encoding Encoding { get; } = encoding;
    public bool UnicodeCharacters { get; } = unicodeCharacters;

    public ReadOnlyMemory<byte> Take(int length)
    {
        if (length < 0 || length > Remaining)
        {
            throw new InvalidDataException($"Truncated data at byte {Position}: requested {length}, remaining {Remaining}.");
        }
        var result = data.Slice(Position, length);
        Position += length;
        return result;
    }

    public byte Byte() => Take(1).Span[0];
    public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2).Span);
    public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4).Span);
    public int Int32() => unchecked((int)UInt32());
    public ulong UInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8).Span);

    public int Count(int minimumItemSize = 1)
    {
        var count = UInt32();
        if (count > int.MaxValue || count > Remaining / minimumItemSize)
        {
            throw new InvalidDataException($"Invalid count {count} at byte {Position - 4}.");
        }
        return (int)count;
    }

    public LsbString String() => saveStrings ? LsbString.FromSaveBytes(Take(Count()).Span, Encoding) : LsbString.FromBytes(Take(Count()).Span, Encoding);

    public void RequireEnd()
    {
        if (Remaining != 0)
        {
            throw new InvalidDataException($"Unexpected {Remaining} trailing bytes at byte {Position}.");
        }
    }
}
