namespace LiveMaker.Core.Archive;

public enum VfCompressionMethod : byte
{
    Zlib = 0,
    None = 1,
    Encrypted = 2,
    EncryptedZlib = 3,
}

public enum VfSourceKind
{
    Standalone,
    Executable,
    SplitIndex,
    SplitData,
}

/// <summary>Directory metadata; decoded size is unknown for zlib until the entry has been read.</summary>
public sealed class VfEntry
{
    private long uncompressedSize;

    internal VfEntry(VfArchive owner, string name, byte[] rawNameBytes, long offset, long storedSize,
        VfCompressionMethod compressionMethod, uint unknown, uint checksum, byte encryptionFlag)
    {
        Owner = owner;
        Name = name;
        RawNameBytes = rawNameBytes;
        Offset = offset;
        StoredSize = storedSize;
        CompressionMethod = compressionMethod;
        Unknown = unknown;
        Checksum = checksum;
        EncryptionFlag = encryptionFlag;
        uncompressedSize = IsCompressed ? -1 : PayloadSize;
    }

    internal VfArchive Owner { get; }
    public string Name { get; }
    /// <summary>Patched VF directories retain old records under a leading forward slash.</summary>
    public bool IsSuperseded => Name.StartsWith('/');
    /// <summary>Original name bytes after directory deobfuscation, before Unicode decoding.</summary>
    public ReadOnlyMemory<byte> RawNameBytes { get; }
    public long Offset { get; }
    public long StoredSize { get; }
    public long CompressedSize => StoredSize;
    public long PayloadSize => StoredSize - (IsEncrypted && StoredSize >= 8 ? 8 : 0);
    public long? UncompressedSize => Interlocked.Read(ref uncompressedSize) is var size && size >= 0 ? size : null;
    public VfCompressionMethod CompressionMethod { get; }
    public bool IsCompressed => CompressionMethod is VfCompressionMethod.Zlib or VfCompressionMethod.EncryptedZlib;
    public bool IsEncrypted => CompressionMethod is VfCompressionMethod.Encrypted or VfCompressionMethod.EncryptedZlib;
    public uint Unknown { get; }
    public uint Checksum { get; }
    public byte EncryptionFlag { get; }

    internal void SetUncompressedSize(long size) => Interlocked.Exchange(ref uncompressedSize, size);
}
