using System.Globalization;
using System.Security.Cryptography;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Vm;

/// <summary>Player-owned save.dat with atomic replacement and read-only legacy import.</summary>
public sealed class VmSaveStore
{
    private readonly SaveReadOptions options;
    public SaveDatFile File { get; }
    public string? Path { get; }
    public VmSaveStore(LmEncoding encoding, string? directory = null, string? gameDirectory = null, bool importLegacy = true)
    {
        options = new() { Encoding = encoding.GameEncoding, ParseGames = false };
        if (directory is not null)
        {
            directory = System.IO.Path.GetFullPath(directory);
            if (gameDirectory is not null)
            {
                var game = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(gameDirectory));
                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (directory.Equals(game, comparison) || directory.StartsWith(game + System.IO.Path.DirectorySeparatorChar, comparison))
                    throw new ArgumentException("Save directory must be outside the game directory.", nameof(directory));
            }
            Path = System.IO.Path.Combine(directory, "save.dat");
        }
        var source = Path is not null && System.IO.File.Exists(Path) ? Path : importLegacy && gameDirectory is not null
            ? System.IO.Path.Combine(gameDirectory, "save.dat") : null;
        File = source is not null && System.IO.File.Exists(source) ? SaveDatFile.Read(source, options) : new() { Encoding = encoding.GameEncoding };
    }
    public static string DefaultDirectory(string game, string? playerDirectory = null)
    {
        var identity = System.IO.Path.GetFullPath(Directory.Exists(game) ? game : System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(game))!);
        if (OperatingSystem.IsWindows()) identity = identity.ToUpperInvariant();
        var hash = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)))[..20];
        return System.IO.Path.Combine(playerDirectory ?? AppContext.BaseDirectory, "saves", hash);
    }
    internal static string SlotKey(int slot) => "GAMESAVEDATA" + slot.ToString(CultureInfo.InvariantCulture);
    internal static string ExtraKey(int slot) => "LMPLAYER_VM_" + slot.ToString(CultureInfo.InvariantCulture);
    internal SaveDatEntry? Find(string key) => File.Entries.Find(key);
    internal SaveRecord? ReadSlot(int slot, Func<string, int, SaveCommandKind> resolver, Func<string, int> trackCount)
    {
        var entry = Find(SlotKey(slot));
        return entry is null ? null : entry.Record ??= SaveDataCodec.ReadGame(entry.Payload.View, options with { ResolveCommand = resolver, ResolveTrackCount = trackCount });
    }
    public string GetCaption(int slot)
    {
        var entry = Find(SlotKey(slot));
        if (entry is null) return "";
        if (Find(ExtraKey(slot)) is { } companion)
        {
            try
            {
                var extra = System.Text.Json.JsonSerializer.Deserialize(companion.GetBytes(), VmSaveJson.Default.VmSaveSupplement);
                if (extra is { Version: 1, Strings.Length: > 0 } && extra.NativeHash == Convert.ToHexStringLower(SHA256.HashData(entry.GetBytes()))) return extra.Strings[0];
            }
            catch (System.Text.Json.JsonException) { }
        }
        if (entry.Record is not null) return entry.Record.Text("Caption");
        using var reader = new BinaryReader(entry.Payload.OpenRead());
        reader.ReadInt32(); var length = reader.ReadInt32();
        if (length < 0 || length > reader.BaseStream.Length - 8) throw new InvalidDataException("Invalid save caption length.");
        return NativeStringBytes.Decode(reader.ReadBytes(length), options.Encoding);
    }
    internal void Put(string key, SaveRecord record) { var entry = GetOrAdd(key); entry.Record = record; entry.Payload = GameFileData.Empty; }
    internal void Put(string key, byte[] data) { var entry = GetOrAdd(key); entry.Record = null; entry.Payload = new(data.ToArray()); }
    internal void Remove(string key) => File.Entries.RemoveAll(e => string.Equals(e.Name, key, StringComparison.OrdinalIgnoreCase));
    private SaveDatEntry GetOrAdd(string key)
    {
        var entry = Find(key);
        if (entry is null) { entry = new() { Name = key }; File.Entries.Add(entry); }
        return entry;
    }
    internal void Mount(GameFileSystem files) => files.MountSaveResources(
        key => Find(key) is { } entry ? new(entry.Record is null ? entry.Payload : null) : null,
        key => Find(key)?.GetBytes(), (key, bytes) => { Put(key, bytes); Flush(); });
    public void Flush()
    {
        if (Path is null) return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temporary = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.Write(temporary); System.IO.File.Move(temporary, Path, overwrite: true); }
        finally { if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary); }
    }
}
