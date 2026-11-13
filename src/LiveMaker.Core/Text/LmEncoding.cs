using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LiveMaker.Core.Text;

/// <summary>Explicit per-game encoding and BOM/declaration-aware resource readers.</summary>
public sealed class LmEncoding
{
    static LmEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Cp932 = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public LmEncoding(int codePage = 932) : this(Encoding.GetEncoding(codePage)) { }

    public LmEncoding(string name) : this(ResolveEncoding(name)) { }

    public LmEncoding(Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        GameEncoding = Encoding.GetEncoding(encoding.CodePage,
            EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public static Encoding Cp932 { get; }

    public Encoding GameEncoding { get; }

    public string Decode(ReadOnlySpan<byte> bytes) => GameEncoding.GetString(bytes);

    public byte[] Encode(string text) => GameEncoding.GetBytes(text);

    /// <summary>Reads TXT/TSV: a BOM overrides the game encoding; no heuristic detection is used.</summary>
    public string ReadText(Stream stream, bool leaveOpen = false)
    {
        using var reader = new StreamReader(stream, GameEncoding, detectEncodingFromByteOrderMarks: true,
            bufferSize: 4096, leaveOpen: leaveOpen);
        return reader.ReadToEnd();
    }

    public string DecodeText(ReadOnlySpan<byte> bytes)
    {
        using var stream = new MemoryStream(bytes.ToArray(), writable: false);
        return ReadText(stream);
    }

    public string ReadTextFile(string path)
    {
        using var stream = File.OpenRead(path);
        return ReadText(stream);
    }

    /// <summary>XML uses its own encoding declaration (or the XML UTF-8 default).</summary>
    public static XDocument ReadXml(Stream stream, bool leaveOpen = false)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            CloseInput = !leaveOpen,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
    }

    public static XDocument DecodeXml(ReadOnlySpan<byte> bytes)
    {
        using var stream = new MemoryStream(bytes.ToArray(), writable: false);
        return ReadXml(stream);
    }

    private static Encoding ResolveEncoding(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var digits = name.StartsWith("cp", StringComparison.OrdinalIgnoreCase) ? name.AsSpan(2) : name.AsSpan();
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var codePage)
            ? Encoding.GetEncoding(codePage) : Encoding.GetEncoding(name);
    }
}
