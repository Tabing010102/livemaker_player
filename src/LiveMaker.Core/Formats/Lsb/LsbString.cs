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
        new(encoding.GetString(bytes), encoding, bytes.ToArray());

    public static LsbString FromText(string text, Encoding encoding) => new(text, encoding, null);

    /// <summary>Encoding is explicit; no per-string encoding detection is performed.</summary>
    public byte[] GetBytes() => IsUnmodified ? (byte[])originalBytes!.Clone() : Encoding.GetBytes(Text);

    internal void Write(BinaryWriter writer)
    {
        var bytes = IsUnmodified ? originalBytes! : Encoding.GetBytes(Text);
        writer.Write((uint)bytes.Length);
        writer.Write(bytes);
    }

    public override string ToString() => Text;
}
