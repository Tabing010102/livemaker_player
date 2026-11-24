namespace LiveMaker.Core.Archive;

// Directory and scramble algorithms are derived from pylivemaker (GPL-3.0-or-later).
internal sealed class VfObfuscator
{
    private uint key;
    public uint Next() => key = unchecked(key * 5 + 0x75D6EE39);

    // VF101+ uses CDQ on the next 32-bit key before XORing the entire little-endian offset.
    public long TransformOffset(long value, uint version)
    {
        var next = Next();
        return value ^ (version >= 101 ? unchecked((int)next) : (long)next);
    }
}

public static class VfChecksum
{
    private static readonly uint[] Table = CreateTable();

    /// <summary>Standard CRC-32/ISO-HDLC, used by TVrFile.ChecksumStream.</summary>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc = (crc >> 8) ^ Table[(crc ^ value) & 255];
        }
        return ~crc;
    }

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value >> 1) ^ ((value & 1) != 0 ? 0xEDB88320 : 0);
            }
            table[i] = value;
        }
        return table;
    }
}
