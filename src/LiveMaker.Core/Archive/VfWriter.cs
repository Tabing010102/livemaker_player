using System.Globalization;
using System.IO.Compression;
using System.Text;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Archive;

public sealed record VfWriterOptions
{
    public uint Version { get; init; } = 102;
    public Encoding NameEncoding { get; init; } = LmEncoding.Cp932;
    public bool Split { get; init; }
    public long VolumeSize { get; init; } = VfArchive.DefaultVolumeSize;
    /// <summary>Path to a runtime-only executable stub, without an appended VF archive.</summary>
    public string? ExecutablePrefixPath { get; init; }
    public bool IncludeTrailer { get; init; }
}

/// <summary>Sequential VF builder. Entries are spooled beside the output; call Write to finish.</summary>
public sealed class VfWriter : IDisposable
{
    private readonly string path;
    private readonly VfWriterOptions options;
    private readonly FileStream spool;
    private readonly List<PendingEntry> entries = [];
    private readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
    private bool written;
    private bool disposed;

    public VfWriter(string path, VfWriterOptions? options = null)
    {
        this.path = Path.GetFullPath(path);
        this.options = options ?? new VfWriterOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.options.VolumeSize);
        if (this.options.Version < 100)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "VF version must be at least 100.");
        }
        if (this.options.ExecutablePrefixPath != null && IsSplit)
        {
            throw new ArgumentException("Executable VF archives cannot be split.", nameof(options));
        }
        if (IsSplit && !HasExternalIndex && !string.Equals(Path.GetExtension(path), ".dat", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A split archive needs a .dat or .ext output path.", nameof(path));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(this.path)!);
        spool = new FileStream(this.path + "." + Guid.NewGuid().ToString("N") + ".tmp", FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
    }

    private bool HasExternalIndex => string.Equals(Path.GetExtension(path), ".ext", StringComparison.OrdinalIgnoreCase);
    private bool IsSplit => options.Split || HasExternalIndex;

    public void Add(string name, ReadOnlySpan<byte> data, VfCompressionMethod compressionMethod = VfCompressionMethod.Zlib,
        uint unknown = 0, byte? encryptionFlag = null, int chunkSize = 65536, uint seed = 0)
    {
        EnsureWritable();
        var normalized = GamePath.Normalize(name);
        var rawName = options.NameEncoding.GetBytes(normalized);
        if (!Enum.IsDefined(compressionMethod))
        {
            throw new ArgumentOutOfRangeException(nameof(compressionMethod));
        }
        var encrypted = compressionMethod is VfCompressionMethod.Encrypted or VfCompressionMethod.EncryptedZlib;
        var flag = encryptionFlag ?? (encrypted ? (byte)1 : (byte)0);
        byte[] stored;
        if (compressionMethod is VfCompressionMethod.Zlib or VfCompressionMethod.EncryptedZlib)
        {
            using var output = new MemoryStream();
            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(data);
            }
            stored = output.ToArray();
        }
        else
        {
            stored = data.ToArray();
        }
        if (encrypted)
        {
            stored = TScramble.Encrypt(stored, chunkSize, seed);
        }
        var checksum = VfChecksum.Compute(flag == 0 ? stored : data);
        AddStored(normalized, rawName, stored, compressionMethod, unknown, checksum, flag);
    }

    /// <summary>Preserves name bytes, flags, CRC and the original compressed/encrypted payload.</summary>
    public void AddRaw(VfEntry entry, ReadOnlySpan<byte> storedData)
    {
        EnsureWritable();
        ArgumentNullException.ThrowIfNull(entry);
        if (storedData.Length != entry.StoredSize)
        {
            throw new ArgumentException("Raw entry size does not match directory metadata.", nameof(storedData));
        }
        AddStored(entry.Name, entry.RawNameBytes.ToArray(), storedData, entry.CompressionMethod,
            entry.Unknown, entry.Checksum, entry.EncryptionFlag);
    }

    /// <summary>Creates new output files; existing files are never overwritten.</summary>
    public void Write()
    {
        EnsureWritable();
        var directorySize = checked(18L + entries.Sum(entry => 22L + entry.Name.Length));
        var dataStart = HasExternalIndex ? 0 : directorySize;
        var total = checked(dataStart + spool.Length);
        if (total > uint.MaxValue)
        {
            throw new NotSupportedException("The verified VF offset layout is limited to UInt32 offsets.");
        }
        if (IsSplit && !HasExternalIndex && directorySize > options.VolumeSize)
        {
            throw new InvalidOperationException("VF directory must fit in the first data volume.");
        }
        var partCount = IsSplit ? Math.Max(1, (total + options.VolumeSize - 1) / options.VolumeSize) : 1;
        if (partCount > 10000)
        {
            throw new InvalidOperationException("VF requires too many split volumes.");
        }
        var dataPaths = Enumerable.Range(0, (int)partCount)
            .Select(part => part == 0 ? (HasExternalIndex ? Path.ChangeExtension(path, ".dat") : path) :
                Path.ChangeExtension(path, part.ToString("D3", CultureInfo.InvariantCulture))).ToArray();
        foreach (var target in dataPaths.Append(path).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(target))
            {
                throw new IOException($"Output already exists: {target}");
            }
        }
        written = true;
        spool.Position = 0;
        if (HasExternalIndex)
        {
            using var index = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            WriteDirectory(index, dataStart);
        }
        for (var part = 0; part < dataPaths.Length; part++)
        {
            using var output = new FileStream(dataPaths[part], FileMode.CreateNew, FileAccess.Write);
            var archiveOffset = 0L;
            if (part == 0 && options.ExecutablePrefixPath != null)
            {
                using var prefix = File.OpenRead(options.ExecutablePrefixPath);
                if (prefix.Length > uint.MaxValue)
                {
                    throw new NotSupportedException("Executable prefix is too large for the VF trailer.");
                }
                prefix.CopyTo(output);
                archiveOffset = output.Position;
            }
            if (part == 0 && !HasExternalIndex)
            {
                WriteDirectory(output, dataStart);
            }
            var remaining = IsSplit ? options.VolumeSize - output.Position : spool.Length;
            CopyExactly(spool, output, Math.Min(remaining, spool.Length - spool.Position));
            if (!IsSplit && (options.IncludeTrailer || options.ExecutablePrefixPath != null))
            {
                using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
                writer.Write((uint)archiveOffset);
                writer.Write("lv"u8);
            }
        }
    }

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            spool.Dispose();
        }
    }

    private void AddStored(string name, byte[] rawName, ReadOnlySpan<byte> stored,
        VfCompressionMethod method, uint unknown, uint checksum, byte flag)
    {
        if (rawName.Length == 0 || rawName.Length > 1_048_576)
        {
            throw new ArgumentException("VF name must contain between 1 and 1048576 bytes.", nameof(name));
        }
        if (!names.Add(VfArchive.NormalizeName(name)))
        {
            throw new ArgumentException($"Duplicate VF name: {name}", nameof(name));
        }
        entries.Add(new PendingEntry(rawName, spool.Position, method, unknown, checksum, flag));
        spool.Write(stored);
    }

    private void WriteDirectory(Stream output, long dataStart)
    {
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write("vf"u8);
        writer.Write(options.Version);
        writer.Write((uint)entries.Count);
        var nameKeys = new VfObfuscator();
        foreach (var entry in entries)
        {
            writer.Write((uint)entry.Name.Length);
            foreach (var value in entry.Name)
            {
                writer.Write((byte)(value ^ nameKeys.Next()));
            }
        }
        var lowKeys = new VfObfuscator();
        var highKeys = new VfObfuscator();
        foreach (var offset in entries.Select(entry => entry.Offset).Append(spool.Length))
        {
            writer.Write(checked((uint)(offset + dataStart)) ^ lowKeys.Next());
            // Native writers sign-extend the obfuscated high field instead of writing the whole key.
            writer.Write(options.Version >= 101 && (highKeys.Next() & 0x80000000) != 0 ? uint.MaxValue : 0);
        }
        foreach (var entry in entries) { writer.Write((byte)entry.Method); }
        foreach (var entry in entries) { writer.Write(entry.Unknown); }
        foreach (var entry in entries) { writer.Write(entry.Checksum); }
        foreach (var entry in entries) { writer.Write(entry.Flag); }
    }

    private static void CopyExactly(Stream input, Stream output, long count)
    {
        var buffer = new byte[65536];
        while (count > 0)
        {
            var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (read == 0)
            {
                throw new EndOfStreamException("VF spool is truncated.");
            }
            output.Write(buffer, 0, read);
            count -= read;
        }
    }

    private void EnsureWritable()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (written)
        {
            throw new InvalidOperationException("VF writer has already been finalized.");
        }
    }

    private sealed record PendingEntry(byte[] Name, long Offset, VfCompressionMethod Method, uint Unknown, uint Checksum, byte Flag);
}
