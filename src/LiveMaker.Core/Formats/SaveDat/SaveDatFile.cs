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
    public byte[] Data { get; set; } = [];
    public VfCompressionMethod Compression { get; set; } = VfCompressionMethod.Zlib;
    public byte[] GetBytes() => Record is null ? (byte[])Data.Clone() : SaveDataCodec.Write(Record);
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
    public List<SaveDatEntry> Entries { get; } = [];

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
            else if (TryGetSlotNumber(entry.Name, out _))
                record = SaveDataCodec.ReadGame(data, options);
            result.Entries.Add(new SaveDatEntry
            {
                Name = entry.Name, Record = record, Data = data, Compression = entry.CompressionMethod,
                OriginalEntry = entry, OriginalStored = archive.ReadRaw(entry), OriginalDecoded = (byte[])data.Clone()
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
        using var writer = new VfWriter(path, new VfWriterOptions
        {
            Version = ArchiveVersion, NameEncoding = Encoding, IncludeTrailer = IncludeTrailer
        });
        foreach (var entry in Entries)
        {
            var data = entry.GetBytes();
            if (entry.OriginalEntry is { } original && entry.Compression == original.CompressionMethod &&
                data.AsSpan().SequenceEqual(entry.OriginalDecoded))
                writer.AddRaw(original, entry.OriginalStored!);
            else
                writer.Add(entry.Name, data, entry.Compression, entry.OriginalEntry?.Unknown ?? 0);
        }
        writer.Write();
    }
}
