using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LiveMaker.Core.Imaging;

internal sealed class MediaReader(ReadOnlyMemory<byte> data, Encoding? encoding = null)
{
    public int Position { get; private set; }
    public int Remaining => data.Length - Position;
    public Encoding Encoding { get; } = encoding ?? LegacyEncoding;
    public static Encoding LegacyEncoding { get; } = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    public ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > Remaining)
            throw new InvalidDataException($"Truncated media at byte {Position}: requested {count}, remaining {Remaining}.");
        var result = data.Span.Slice(Position, count);
        Position += count;
        return result;
    }

    public byte Byte() => Take(1)[0];
    public bool Flag() => Byte() != 0;
    public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    public double Real() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));
    public byte[] Blob() => Take(Int()).ToArray();
    public string String() => Encoding.GetString(Take(Int()));
    public int Count(int max = 1_000_000)
    {
        int count = Int();
        if (count < 0 || count > max) throw new InvalidDataException($"Invalid media count {count} at {Position - 4}.");
        return count;
    }
    public void End()
    {
        if (Remaining != 0) throw new InvalidDataException($"Unexpected {Remaining} trailing bytes at {Position}.");
    }

    public static int Number(string? value, int fallback = 0) =>
        value is null ? fallback : int.Parse(value, CultureInfo.InvariantCulture);

    public static XDocument Xml(ReadOnlyMemory<byte> data, Encoding? fallback = null)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // XmlReader honors the BOM and declaration; undeclared legacy XML uses the game encoding.
        var span = data.Span;
        string prefix = System.Text.Encoding.ASCII.GetString(span[..Math.Min(512, span.Length)]);
        int declarationEnd = prefix.IndexOf("?>", StringComparison.Ordinal);
        bool declared = (span.StartsWith("<?xml"u8) && declarationEnd >= 0 && prefix[..declarationEnd].Contains("encoding", StringComparison.Ordinal)) ||
            span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ||
            span.StartsWith(new byte[] { 0xFF, 0xFE }) || span.StartsWith(new byte[] { 0xFE, 0xFF });
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        if (declared)
        {
            using var stream = new MemoryStream(data.ToArray(), false);
            using var reader = XmlReader.Create(stream, settings);
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        using var text = new StringReader((fallback ?? LegacyEncoding).GetString(span));
        using var xml = XmlReader.Create(text, settings);
        return XDocument.Load(xml, LoadOptions.PreserveWhitespace);
    }
}
