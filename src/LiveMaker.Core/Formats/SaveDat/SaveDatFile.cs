using System.Globalization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Formats.SaveDat;

/// <summary>A decoded save: entry, with original VF storage retained for exact unmodified rewrites.</summary>
public sealed class SaveDatEntry
{
    internal VfEntry? OriginalEntry { get; init; }
    internal byte[]? OriginalStored { get; init; }
    internal byte[]? OriginalDecoded { get; init; }
    public required string Name { get; init; }
    public SaveRecord? Record { get; set; }
    private GameFileData snapshot = GameFileData.Empty;
    private byte[]? editable;
    // Format editing still supports mutation through the public byte array. Only an explicitly
    // exposed array needs comparison; normal mounted entries replace whole immutable snapshots.
    public byte[] Data { get => editable ??= snapshot.View.ToArray(); set => editable = value; }
    internal GameFileData Payload
    {
        get
        {
            if (editable is not null && !snapshot.View.Span.SequenceEqual(editable)) snapshot = new(editable.ToArray());
            return snapshot;
        }
        set { snapshot = value; editable = null; }
    }
    public VfCompressionMethod Compression { get; set; } = VfCompressionMethod.Zlib;
    public byte[] GetBytes() => Record is null ? Payload.View.ToArray() : SaveDataCodec.Write(Record);
}

/// <summary>
/// Standalone original save.dat. Known native entries are parsed completely; arbitrary save: blobs
/// (including screenshots) remain independent entries. Writing always creates a new file.
/// </summary>
public sealed class SaveDatFile
{
    public uint ArchiveVersion { get; set; } = 102;
    public bool IncludeTrailer { get; set; }
    public System.Text.Encoding Encoding { get; init; } = LmEncoding.Cp932;
    public SaveDatEntries Entries { get; } = [];

    public static SaveDatFile Read(string path, SaveReadOptions? options = null)
    {
        options ??= new SaveReadOptions();
        using var archive = VfArchive.Open(path, options.Encoding);
        if (archive.IsExecutable || archive.IsSplit)
            throw new NotSupportedException("Native save.dat is a standalone VF file.");
        var result = new SaveDatFile { ArchiveVersion = archive.Version, IncludeTrailer = archive.HasTrailer, Encoding = options.Encoding };
        foreach (var entry in archive.Entries)
        {
            var data = archive.Read(entry, verifyChecksum: true);
            SaveRecord? record = null;
            if (string.Equals(entry.Name, "STATUSSAVEDATA", StringComparison.OrdinalIgnoreCase))
                record = SaveDataCodec.ReadStatus(data, options);
            else if (options.ParseGames && TryGetSlotNumber(entry.Name, out _))
                record = SaveDataCodec.ReadGame(data, options);
            result.Entries.Add(new SaveDatEntry
            {
                Name = entry.Name, Record = record, Payload = new(data), Compression = entry.CompressionMethod,
                OriginalEntry = entry, OriginalStored = archive.ReadRaw(entry), OriginalDecoded = data
            });
        }
        return result;
    }

    public static bool TryGetSlotNumber(string name, out int slot)
    {
        const string prefix = "GAMESAVEDATA";
        slot = 0;
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(name.AsSpan(prefix.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out slot);
    }

    public string GetCaption(int slot) => Entries.FirstOrDefault(entry => TryGetSlotNumber(entry.Name, out var number) && number == slot)
        ?.Record?.Text("Caption") ?? string.Empty;

    public void Write(string path)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path)) throw new IOException($"Output already exists: {path}");
        var pending = Entries.Select(entry => (Entry: entry, Bytes: entry.GetBytes())).ToArray();
        var changed = pending.Where(item => !CanCopyRaw(item.Entry, item.Bytes)).ToArray();
        var stagingPath = path + "." + Guid.NewGuid().ToString("N") + ".stage.dat";
        try
        {
            // VfWriter.Add accepts filesystem-relative names; native save: names are archive keys.
            // Stage only changed payloads through that writer, then reuse its exact storage metadata
            // with the native key through AddRaw. This avoids duplicating VF compression/CRC logic.
            if (changed.Length != 0)
            {
                using var stagingWriter = new VfWriter(stagingPath);
                for (var i = 0; i < changed.Length; i++)
                {
                    var (entry, bytes) = changed[i];
                    var name = entry.Name;
                    if (name.StartsWith("save:", StringComparison.OrdinalIgnoreCase)) name = name[5..];
                    GamePath.Normalize(name);
                    stagingWriter.Add(i.ToString(CultureInfo.InvariantCulture), bytes, entry.Compression,
                        entry.OriginalEntry?.Unknown ?? 0, entry.OriginalEntry?.EncryptionFlag);
                }
                stagingWriter.Write();
            }
            using var staging = changed.Length == 0 ? null : VfArchive.Open(stagingPath);
            using var writer = new VfWriter(path, new VfWriterOptions
            {
                Version = ArchiveVersion, NameEncoding = Encoding, IncludeTrailer = IncludeTrailer
            });
            var nextChanged = 0;
            foreach (var (entry, bytes) in pending)
            {
                if (CanCopyRaw(entry, bytes)) writer.AddRaw(entry.OriginalEntry!, entry.OriginalStored!);
                else
                {
                    var stored = staging!.Entries[nextChanged++];
                    var metadata = new VfEntry(staging, entry.Name,
                        entry.OriginalEntry?.RawNameBytes.ToArray() ?? Encoding.GetBytes(entry.Name),
                        stored.Offset, stored.StoredSize, stored.CompressionMethod, stored.Unknown, stored.Checksum, stored.EncryptionFlag);
                    writer.AddRaw(metadata, staging.ReadRaw(stored));
                }
            }
            writer.Write();
        }
        finally
        {
            if (File.Exists(stagingPath)) File.Delete(stagingPath);
        }
    }

    private static bool CanCopyRaw(SaveDatEntry entry, byte[] data) =>
        entry.OriginalEntry is { } original && entry.Compression == original.CompressionMethod &&
        data.AsSpan().SequenceEqual(entry.OriginalDecoded);
}
