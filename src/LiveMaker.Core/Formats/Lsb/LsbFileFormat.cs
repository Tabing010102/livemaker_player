using System.Text;

namespace LiveMaker.Core.Formats.Lsb;

public enum LsbFileFormat { Legacy, Utf8 }

/// <summary>File-level Unicode format v1. The native LSB version and layouts follow the magic unchanged.</summary>
public static class LsbExtendedFormat
{
    public static ReadOnlySpan<byte> Magic => "LMU8"u8;
    public static Encoding Utf8 { get; } = new UTF8Encoding(false, true);
}

internal sealed class LsbBinaryWriter(Stream stream, bool unicode, Encoding? legacyEncoding = null) : BinaryWriter(stream)
{
    public bool Unicode { get; } = unicode;
    public Encoding? LegacyEncoding { get; } = legacyEncoding;
}
