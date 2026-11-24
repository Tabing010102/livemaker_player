using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using LiveMaker.Core.Text;
using Microsoft.Win32.SafeHandles;

namespace LiveMaker.Core.Archive;

/// <summary>Read-only VF archive with offset-based, concurrent-safe entry reads.</summary>
public sealed class VfArchive : IDisposable
{
    public const long DefaultVolumeSize = 1L << 30;
    private readonly List<SafeFileHandle> handles = [];
    private readonly Dictionary<string, VfEntry> index = new(StringComparer.OrdinalIgnoreCase);
    private bool disposed;
    private long endOffset;

    private VfArchive(string path, Encoding encoding, long volumeSize)
    {
        Path = System.IO.Path.GetFullPath(path);
        NameEncoding = encoding;
        VolumeSize = volumeSize;
        try
        {
            Load();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string Path { get; }
    public Encoding NameEncoding { get; }
    public uint Version { get; private set; }
    public VfSourceKind SourceKind { get; private set; }
    public bool IsExecutable => SourceKind == VfSourceKind.Executable;
    public bool IsSplit => SourceKind is VfSourceKind.SplitData or VfSourceKind.SplitIndex;
    public long ArchiveOffset { get; private set; }
    public long DirectorySize { get; private set; }
    public long VolumeSize { get; }
    public bool HasTrailer { get; private set; }
    public IReadOnlyList<string> VolumePaths { get; private set; } = [];
    public IReadOnlyList<VfEntry> Entries { get; private set; } = [];
    public long TotalStoredSize => Entries.Sum(entry => entry.StoredSize);

    public static VfArchive Open(string path, Encoding? encoding = null, long volumeSize = DefaultVolumeSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(volumeSize);
        if (Directory.Exists(path))
        {
            return TryOpenDirectory(path, encoding, volumeSize) ??
                throw new FileNotFoundException("No game VF archive found in the directory.", path);
        }
        if (ExtensionPriority(path) == 1 && IsRuntimeOnly(path))
        {
            return FindArchive(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!, encoding, volumeSize,
                System.IO.Path.GetFileNameWithoutExtension(path)) ?? throw new InvalidDataException("EXE has no LiveMaker trailer or companion VF archive.");
        }
        return new VfArchive(path, encoding ?? LmEncoding.Cp932, volumeSize);
    }

    /// <summary>Finds a game archive deterministically, excluding native save.dat and INSTALL.DAT.</summary>
    public static VfArchive? TryOpenDirectory(string directory, Encoding? encoding = null, long volumeSize = DefaultVolumeSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(volumeSize);
        return FindArchive(directory, encoding, volumeSize, null);
    }

    private static VfArchive? FindArchive(string directory, Encoding? encoding, long volumeSize, string? runtimeName)
    {
        var candidates = Directory.EnumerateFiles(directory)
            .Where(path => !string.Equals(System.IO.Path.GetFileName(path), "save.dat", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(System.IO.Path.GetFileName(path), "INSTALL.DAT", StringComparison.OrdinalIgnoreCase))
            .Where(path => ExtensionPriority(path) < 3).ToArray();
        var paired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (runtimeName is not null) paired.Add(runtimeName);
        else
        {
            var indexes = candidates.Where(p => ExtensionPriority(p) == 0).Select(System.IO.Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var exe in candidates.Where(p => ExtensionPriority(p) == 1 && indexes.Contains(System.IO.Path.GetFileNameWithoutExtension(p))))
                if (IsRuntimeOnly(exe)) paired.Add(System.IO.Path.GetFileNameWithoutExtension(exe));
        }
        var ordered = candidates.OrderBy(ExtensionPriority)
            .ThenBy(path => ExtensionPriority(path) == 0 && paired.Contains(System.IO.Path.GetFileNameWithoutExtension(path)) ? 0 : 1)
            .ThenBy(path => string.Equals(System.IO.Path.GetFileNameWithoutExtension(path), "Game", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase).ThenBy(path => path, StringComparer.Ordinal);
        foreach (var candidate in ordered)
        {
            try
            {
                return new VfArchive(candidate, encoding ?? LmEncoding.Cp932, volumeSize);
            }
            catch (InvalidDataException) { }
            catch (EndOfStreamException) { }
        }
        return null;
    }

    private static bool IsRuntimeOnly(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z') return false;
        if (stream.Length < 6) return true;
        stream.Seek(-2, SeekOrigin.End);
        return stream.ReadByte() != 'l' || stream.ReadByte() != 'v';
    }

    public VfEntry GetEntry(string name) => FindEntry(name) ?? throw new FileNotFoundException("VF entry not found.", name);

    public VfEntry? FindEntry(string name) => index.GetValueOrDefault(NormalizeName(name));

    public byte[] Read(string name, bool verifyChecksum = false) => Read(GetEntry(name), verifyChecksum);

    public byte[] Read(VfEntry entry, bool verifyChecksum = false)
    {
        var raw = ReadRaw(entry);
        var data = entry.IsEncrypted ? TScramble.Decrypt(raw) : raw;
        if (entry.IsCompressed)
        {
            using var input = new MemoryStream(data, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            data = output.ToArray();
        }
        entry.SetUncompressedSize(data.LongLength);
        if (verifyChecksum && VfChecksum.Compute(entry.EncryptionFlag == 0 ? raw : data) != entry.Checksum)
        {
            throw new InvalidDataException($"VF checksum mismatch: {entry.Name}");
        }
        return data;
    }

    public byte[] ReadRaw(VfEntry entry)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReferenceEquals(entry.Owner, this))
        {
            throw new ArgumentException("Entry belongs to a different archive.", nameof(entry));
        }
        if (entry.StoredSize > Array.MaxLength)
        {
            throw new NotSupportedException("This entry is too large for the byte-array entry API.");
        }
        var bytes = new byte[(int)entry.StoredSize];
        ReadData(entry.Offset, bytes);
        return bytes;
    }

    public void Extract(VfEntry entry, string directory, bool overwrite = false)
    {
        var path = GamePath.GetContainedPath(directory, GamePath.Normalize(entry.Name));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        using var output = new FileStream(path, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write);
        output.Write(Read(entry));
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        foreach (var handle in handles)
        {
            handle.Dispose();
        }
    }

    private void Load()
    {
        using var file = File.OpenRead(Path);
        using var reader = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
        var signature = ReadExact(reader, 2);
        var executable = signature.AsSpan().SequenceEqual("MZ"u8);
        uint trailerOffset = 0;
        if (file.Length >= 6)
        {
            file.Position = file.Length - 6;
            var tail = ReadExact(reader, 6);
            HasTrailer = tail.AsSpan(4).SequenceEqual("lv"u8);
            trailerOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail);
            if (executable)
            {
                if (!HasTrailer)
                {
                    throw new InvalidDataException("EXE has no LiveMaker trailer.");
                }
                ArchiveOffset = trailerOffset;
            }
        }
        if (executable && !HasTrailer)
        {
            throw new InvalidDataException("EXE has no LiveMaker trailer.");
        }
        file.Position = ArchiveOffset;
        if (!ReadExact(reader, 2).AsSpan().SequenceEqual("vf"u8))
        {
            throw new InvalidDataException("Missing VF signature.");
        }
        Version = reader.ReadUInt32();
        if (Version < 100)
        {
            throw new InvalidDataException("VF versions below 100 are not supported by the reference layout.");
        }
        var countValue = reader.ReadUInt32();
        if (countValue > 1_000_000 || countValue > (file.Length - file.Position) / 22)
        {
            throw new InvalidDataException("Invalid VF entry count.");
        }
        var count = (int)countValue;
        var names = new byte[count][];
        var nameKeys = new VfObfuscator();
        for (var i = 0; i < count; i++)
        {
            var length = reader.ReadUInt32();
            if (length > 1_048_576 || length > file.Length - file.Position)
            {
                throw new InvalidDataException("Invalid VF filename length.");
            }
            var name = ReadExact(reader, (int)length);
            for (var j = 0; j < name.Length; j++)
            {
                name[j] ^= (byte)nameKeys.Next();
            }
            names[i] = name;
        }
        var offsets = new long[count + 1];
        var lowKeys = new VfObfuscator();
        var highKeys = new VfObfuscator();
        for (var i = 0; i <= count; i++)
        {
            var low = reader.ReadUInt32() ^ lowKeys.Next();
            var high = reader.ReadUInt32();
            if (Version >= 101)
            {
                high ^= highKeys.Next();
            }
            // Only the sign bit of the high field is meaningful to the known VF implementation.
            if ((high & 0x80000000) != 0)
            {
                throw new NotSupportedException("VF high-offset sign bit is set; no supported reference layout defines a usable offset.");
            }
            offsets[i] = low;
            if (i > 0 && offsets[i] < offsets[i - 1])
            {
                throw new InvalidDataException("VF offsets are not monotonically increasing.");
            }
        }
        endOffset = offsets[^1];
        var methods = ReadExact(reader, count);
        var unknown = new uint[count];
        var checksums = new uint[count];
        for (var i = 0; i < count; i++)
        {
            unknown[i] = reader.ReadUInt32();
        }
        for (var i = 0; i < count; i++)
        {
            checksums[i] = reader.ReadUInt32();
        }
        var flags = ReadExact(reader, count);
        DirectorySize = file.Position - ArchiveOffset;
        var extension = System.IO.Path.GetExtension(Path);
        SourceKind = executable ? VfSourceKind.Executable :
            string.Equals(extension, ".ext", StringComparison.OrdinalIgnoreCase) ? VfSourceKind.SplitIndex : VfSourceKind.Standalone;
        var volumes = new List<string> { SourceKind == VfSourceKind.SplitIndex ? System.IO.Path.ChangeExtension(Path, ".dat") : Path };
        if (!executable && (SourceKind == VfSourceKind.SplitIndex || string.Equals(extension, ".dat", StringComparison.OrdinalIgnoreCase)))
        {
            var required = endOffset == 0 ? 1 : (endOffset - 1) / VolumeSize + 1;
            if (required > 10000)
            {
                throw new InvalidDataException("VF requires too many split volumes.");
            }
            for (var part = 1; part < required; part++)
            {
                volumes.Add(System.IO.Path.ChangeExtension(Path, part.ToString("D3", CultureInfo.InvariantCulture)));
            }
            if (volumes.Count > 1 && SourceKind != VfSourceKind.SplitIndex)
            {
                SourceKind = VfSourceKind.SplitData;
            }
        }
        if (SourceKind != VfSourceKind.SplitIndex && offsets[0] < DirectorySize)
        {
            throw new InvalidDataException("VF data overlaps its directory.");
        }
        if (SourceKind == VfSourceKind.SplitData && DirectorySize > VolumeSize)
        {
            throw new InvalidDataException("VF directory must fit in the first data volume.");
        }
        if (!executable)
        {
            HasTrailer = HasTrailer && !IsSplit && trailerOffset == 0 && file.Length == endOffset + 6;
        }
        foreach (var volume in volumes)
        {
            handles.Add(File.OpenHandle(volume, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess));
        }
        VolumePaths = volumes.AsReadOnly();
        var logicalLength = ArchiveOffset + endOffset;
        for (var part = 0; part < handles.Count; part++)
        {
            var required = IsSplit ? Math.Min(VolumeSize, Math.Max(0, logicalLength - part * VolumeSize)) : logicalLength;
            if (RandomAccess.GetLength(handles[part]) < required)
            {
                throw new InvalidDataException($"VF data is truncated: {volumes[part]}");
            }
        }
        var entries = new VfEntry[count];
        for (var i = 0; i < count; i++)
        {
            if (methods[i] > 3)
            {
                throw new InvalidDataException($"Unknown VF compression method: {methods[i]}");
            }
            var entry = new VfEntry(this, NameEncoding.GetString(names[i]), names[i], offsets[i], offsets[i + 1] - offsets[i],
                (VfCompressionMethod)methods[i], unknown[i], checksums[i], flags[i]);
            entries[i] = entry;
            if (!index.TryAdd(NormalizeName(entry.Name), entry))
            {
                throw new InvalidDataException($"Duplicate normalized VF name: {entry.Name}");
            }
        }
        Entries = Array.AsReadOnly(entries);
    }

    private void ReadData(long offset, Span<byte> bytes)
    {
        var absolute = ArchiveOffset + offset;
        while (!bytes.IsEmpty)
        {
            var part = IsSplit ? (int)(absolute / VolumeSize) : 0;
            var within = IsSplit ? absolute % VolumeSize : absolute;
            var length = IsSplit ? (int)Math.Min(bytes.Length, VolumeSize - within) : bytes.Length;
            var read = RandomAccess.Read(handles[part], bytes[..length], within);
            if (read == 0)
            {
                throw new EndOfStreamException("VF entry data is truncated.");
            }
            absolute += read;
            bytes = bytes[read..];
        }
    }

    private static byte[] ReadExact(BinaryReader reader, int count)
    {
        var bytes = reader.ReadBytes(count);
        if (bytes.Length != count)
        {
            throw new EndOfStreamException("VF directory is truncated.");
        }
        return bytes;
    }

    private static int ExtensionPriority(string path) => System.IO.Path.GetExtension(path).ToUpperInvariant() switch
    {
        ".EXT" => 0,
        ".EXE" => 1,
        ".DAT" => 2,
        _ => 3,
    };

    internal static string NormalizeName(string name)
    {
        var normalized = name.Replace('/', '\\');
        while (normalized.StartsWith(".\\", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }
        return normalized;
    }
}
