using System.Buffers.Binary;

namespace LiveMaker.Core.Archive;

/// <summary>LiveMaker Pro block permutation, compatible with pylivemaker's scramble.py.</summary>
public static class TScramble
{
    private const uint Key = 0xF8EA;

    public static byte[] Decrypt(ReadOnlySpan<byte> data)
    {
        // The native/reference short-entry convention has no header.
        if (data.Length < 8)
        {
            return data.ToArray();
        }
        var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (chunkSize <= 0)
        {
            throw new InvalidDataException("TScramble chunk size must be positive.");
        }
        var seed = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        var body = data[8..];
        var result = new byte[body.Length];
        var position = 0;
        foreach (var index in Permutation(ChunkCount(body.Length, chunkSize), seed ^ Key))
        {
            var start = checked(index * chunkSize);
            var chunk = body.Slice(start, Math.Min(chunkSize, body.Length - start));
            chunk.CopyTo(result.AsSpan(position));
            position += chunk.Length;
        }
        return result;
    }

    public static byte[] Encrypt(ReadOnlySpan<byte> data, int chunkSize = 65536, uint seed = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        var result = new byte[checked(data.Length + 8)];
        BinaryPrimitives.WriteInt32LittleEndian(result, chunkSize);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), seed);
        var position = 0;
        // The last (possibly partial) physical chunk is also last in this permutation.
        foreach (var index in Permutation(ChunkCount(data.Length, chunkSize), seed ^ Key))
        {
            var start = checked(index * chunkSize);
            var length = Math.Min(chunkSize, data.Length - start);
            data.Slice(position, length).CopyTo(result.AsSpan(start + 8));
            position += length;
        }
        return result;
    }

    private static int ChunkCount(int length, int chunkSize) => (int)(((long)length + chunkSize - 1) / chunkSize);

    private static int[] Permutation(int count, uint seed)
    {
        var random = new ScrambleRandom(seed);
        var sequence = new int[count];
        // An order-statistics tree avoids the reference implementation's quadratic list removal.
        var available = new int[checked(count + 1)];
        for (var i = 1; i <= count; i++)
        {
            available[i] = i & -i;
        }
        for (var i = 0; i < count; i++)
        {
            var remaining = count - i;
            var rank = remaining == 1 ? 0 : (int)(((ulong)random.Next() * (uint)(remaining - 1)) >> 32);
            var index = 0;
            var step = 1;
            while (step <= count / 2)
            {
                step <<= 1;
            }
            for (; step > 0; step >>= 1)
            {
                var next = index + step;
                if (next <= count && available[next] <= rank)
                {
                    index = next;
                    rank -= available[next];
                }
            }
            sequence[index] = i;
            for (var next = index + 1; next <= count; next += next & -next)
            {
                available[next]--;
            }
        }
        return sequence;
    }

    private sealed class ScrambleRandom
    {
        private readonly uint[] state = new uint[5];

        public ScrambleRandom(uint seed)
        {
            if (seed == 0)
            {
                seed = uint.MaxValue;
            }
            for (var i = 0; i < state.Length; i++)
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                state[i] = seed;
            }
            for (var i = 0; i < 19; i++)
            {
                Next();
            }
        }

        public uint Next()
        {
            var value = unchecked((ulong)state[3] * 0x7DD4FFC7 + (ulong)state[2] * 0x5D4 +
                (ulong)state[1] * 0x6F0 + (ulong)state[0] * 0x13FB + state[4]);
            state[4] = (uint)(value >> 32);
            state[3] = state[2];
            state[2] = state[1];
            state[1] = state[0];
            state[0] = (uint)value;
            return state[0];
        }
    }
}
