using System.Buffers.Binary;

namespace LiveMaker.Core.Formats.Lsb;

/// <summary>Little-endian Delphi Extended, preserving all 80 bits including NaN payloads.</summary>
public sealed class Extended80
{
    private readonly byte[] bytes;

    public Extended80(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 10)
        {
            throw new ArgumentException("An Extended value occupies exactly ten bytes.", nameof(bytes));
        }
        this.bytes = bytes.ToArray();
    }

    public ReadOnlyMemory<byte> RawBytes => bytes;

    public double Value
    {
        get
        {
            var significand = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
            var signExponent = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
            var exponent = signExponent & 0x7fff;
            var negative = (signExponent & 0x8000) != 0;
            if (exponent == 0x7fff)
            {
                return significand == 0x8000000000000000
                    ? (negative ? double.NegativeInfinity : double.PositiveInfinity)
                    : double.NaN;
            }
            var value = Math.ScaleB((double)significand, (exponent == 0 ? 1 : exponent) - 16383 - 63);
            return negative ? -value : value;
        }
    }

    public static Extended80 FromDouble(double value)
    {
        var bits = BitConverter.DoubleToUInt64Bits(value);
        var negative = (bits >> 63) != 0;
        var exponent = (int)((bits >> 52) & 0x7ff);
        var fraction = bits & 0xfffffffffffff;
        ulong significand;
        int extendedExponent;
        if (exponent == 0x7ff)
        {
            extendedExponent = 0x7fff;
            significand = 0x8000000000000000 | (fraction << 11);
        }
        else if (exponent == 0 && fraction == 0)
        {
            extendedExponent = 0;
            significand = 0;
        }
        else
        {
            var unbiased = exponent == 0 ? -1022 : exponent - 1023;
            significand = exponent == 0 ? fraction : fraction | (1UL << 52);
            while ((significand & (1UL << 52)) == 0)
            {
                significand <<= 1;
                unbiased--;
            }
            significand <<= 11;
            extendedExponent = unbiased + 16383;
        }
        var bytes = new byte[10];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, significand);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), (ushort)(extendedExponent | (negative ? 0x8000 : 0)));
        return new(bytes);
    }
}
