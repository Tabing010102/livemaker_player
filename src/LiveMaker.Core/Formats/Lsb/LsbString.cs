using System.Text;

namespace LiveMaker.Core.Formats.Lsb;

/// <summary>A decoded string that retains its original, possibly non-canonical byte spelling.</summary>
public sealed class LsbString
{
    private readonly byte[]? originalBytes;
    private readonly string? originalText;

    private LsbString(string text, Encoding encoding, byte[]? bytes)
    {
        Text = text;
        Encoding = encoding;
        originalBytes = bytes;
        originalText = bytes is null ? null : text;
    }

    public string Text { get; set; }
    public Encoding Encoding { get; }
    public bool HasOriginalBytes => originalBytes is not null;
    public bool IsUnmodified => originalBytes is not null && string.Equals(Text, originalText, StringComparison.Ordinal);
    public ReadOnlyMemory<byte> OriginalBytes => originalBytes ?? ReadOnlyMemory<byte>.Empty;

    public static LsbString FromBytes(ReadOnlySpan<byte> bytes, Encoding encoding) =>
        new(Decode(bytes, encoding), encoding, bytes.ToArray());

    public static LsbString FromText(string text, Encoding encoding) => new(text, encoding, null);

    internal static LsbString FromSaveBytes(ReadOnlySpan<byte> bytes, Encoding encoding) =>
        new(Core.Text.NativeStringBytes.Decode(bytes, encoding), encoding, bytes.ToArray());

    internal static LsbString FromSaveText(string text, Encoding encoding) =>
        new(text, encoding, Core.Text.NativeStringBytes.Original(text, encoding));

    /// <summary>Encoding is explicit; no per-string encoding detection is performed.</summary>
    public byte[] GetBytes() => IsUnmodified ? (byte[])originalBytes!.Clone() : Encoding.GetBytes(Text);

    internal byte[] GetBytes(BinaryWriter writer) => writer is LsbBinaryWriter { Unicode: true }
        ? LsbExtendedFormat.Utf8.GetBytes(Text) : writer is LsbBinaryWriter { LegacyEncoding: { } target } && target.CodePage != Encoding.CodePage
            ? target.GetBytes(Text) : GetBytes();

    internal void Write(BinaryWriter writer)
    {
        var bytes = GetBytes(writer);
        writer.Write((uint)bytes.Length);
        writer.Write(bytes);
    }

    private static string Decode(ReadOnlySpan<byte> bytes, Encoding encoding)
    {
        try { return encoding.GetString(bytes); }
        catch (DecoderFallbackException) when (encoding.CodePage == 932)
        {
            // .NET stores some valid CP932 duplicate mappings (e.g. 8790 -> U+2252)
            // in its decoder best-fit table. ExceptionFallback excludes that table.
            // Consult it only for individual rejected characters, never accepting
            // its replacement character for undefined or truncated byte sequences.
            var legacy = Encoding.GetEncoding(encoding.CodePage);
            var replacement = legacy.GetString([0x81]);
            var result = new StringBuilder(bytes.Length);
            for (var offset = 0; offset < bytes.Length;)
            {
                var lead = bytes[offset];
                var width = lead is >= 0x81 and <= 0x9f or >= 0xe0 and <= 0xfc ? 2 : 1;
                var character = bytes.Slice(offset, Math.Min(width, bytes.Length - offset));
                try { result.Append(encoding.GetString(character)); }
                catch (DecoderFallbackException)
                {
                    var mapped = legacy.GetString(character);
                    if (mapped.Length != 1 || mapped[0] is '?' or '\ufffd' || mapped.Equals(replacement, StringComparison.Ordinal)) throw;
                    result.Append(mapped);
                }
                offset += character.Length;
            }
            return result.ToString();
        }
    }

    public override string ToString() => Text;
}
