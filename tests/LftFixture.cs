using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LiveMaker.Tests.TestSupport;

internal static class LftFixture
{
    // Constructed from the native reader's 308-byte header and 18-byte directory record; no game bytes.
    internal static byte[] Create(bool invalidOffset = false)
    {
        byte[] header = new byte[322]; "LivePixelFont\0"u8.CopyTo(header); Put32(header, 14, 100);
        "Pixel Test"u8.CopyTo(header.AsSpan(26)); Put32(header, 90, 8); Put32(header, 102, 2);
        Put32(header, 114, 6); Put32(header, 118, 2);
        using var raw = new MemoryStream(); using (var writer = new BinaryWriter(raw, Encoding.UTF8, true))
            foreach (ushort code in new ushort[] { 0x41, 0x82a0 })
            { writer.Write(code); writer.Write((ushort)3); writer.Write((ushort)2); writer.Write((short)-1); writer.Write((short)6); writer.Write((ushort)5); writer.Write((ushort)0); writer.Write(invalidOffset ? 1000 : 0); }
        using var compressed = new MemoryStream(); using (var zip = new ZLibStream(compressed, CompressionLevel.Optimal, true)) zip.Write(raw.ToArray());
        Put32(header, 18, (int)compressed.Length); Put32(header, 22, 8);
        return [.. header, .. compressed.ToArray(), 0, 128, 255, 77, 255, 128, 0, 77];
    }
    private static void Put32(byte[] b, int p, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p), v);
}
