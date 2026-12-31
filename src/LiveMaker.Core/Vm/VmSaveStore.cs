using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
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
    private readonly string? originalBackupPath;
    public VmSaveStore(LmEncoding encoding, string? directory = null, string? gameDirectory = null, bool importLegacy = true,
        string? saveFilePath = null, string? originalBackupPath = null)
    {
        options = new() { Encoding = encoding.GameEncoding, ParseGames = false };
        if (saveFilePath is not null)
        {
            Path = System.IO.Path.GetFullPath(saveFilePath);
            this.originalBackupPath = originalBackupPath is null ? null : System.IO.Path.GetFullPath(originalBackupPath);
        }
        else if (directory is not null)
        {
            directory = System.IO.Path.GetFullPath(directory);
            if (gameDirectory is not null)
            {
                var game = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(gameDirectory));
                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (directory.Equals(game, comparison) || game.StartsWith(directory + System.IO.Path.DirectorySeparatorChar, comparison))
                    throw new ArgumentException("Save directory cannot contain the game directory.", nameof(directory));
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
        else if (OperatingSystem.IsMacOS()) identity = identity.Normalize();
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
            // Listing slots needs only strings[0]. Do not construct the saved scene, DB and history.
            var json = companion.Record is null ? companion.Payload.View.Span : companion.GetBytes();
            if (ReadCaptionHeader(json) is { } header)
            {
                var native = entry.Record is null ? entry.Payload.View.Span : entry.GetBytes();
                if (header.Hash == Convert.ToHexStringLower(SHA256.HashData(native))) return header.Caption;
            }
        }
        if (entry.Record is not null) return entry.Record.Text("Caption");
        using var reader = new BinaryReader(entry.Payload.OpenRead());
        reader.ReadInt32(); var length = reader.ReadInt32();
        if (length < 0 || length > reader.BaseStream.Length - 8) throw new InvalidDataException("Invalid save caption length.");
        return NativeStringBytes.Decode(reader.ReadBytes(length), options.Encoding);
    }
    private static (string Hash, string Caption)? ReadCaptionHeader(ReadOnlySpan<byte> utf8)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            int? version = null; string? hash = null, caption = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool isVersion = reader.ValueTextEquals("version"u8), isHash = reader.ValueTextEquals("nativeHash"u8), isStrings = reader.ValueTextEquals("strings"u8);
                if (!reader.Read()) return null;
                if (isVersion)
                {
                    if (version is not null || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int value)) return null;
                    version = value;
                }
                if (isHash) hash = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                if (isStrings)
                {
                    var first = reader;
                    caption = first.TokenType == JsonTokenType.StartArray && first.Read() && first.TokenType == JsonTokenType.String ? first.GetString() : null;
                }
                reader.Skip();
            }
            return reader.TokenType == JsonTokenType.EndObject && !reader.Read() && version == 1 && hash is not null && caption is not null ? (hash, caption) : null;
        }
        // The reader reports malformed JSON as JsonException, but invalid Unicode strings as InvalidOperationException.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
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
        if (originalBackupPath is not null && System.IO.File.Exists(Path) && !System.IO.File.Exists(originalBackupPath))
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(originalBackupPath)!);
            string backupTemporary = originalBackupPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { System.IO.File.Copy(Path, backupTemporary); System.IO.File.Move(backupTemporary, originalBackupPath); }
            finally { if (System.IO.File.Exists(backupTemporary)) System.IO.File.Delete(backupTemporary); }
        }
        var temporary = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.Write(temporary); System.IO.File.Move(temporary, Path, overwrite: true); }
        finally { if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary); }
    }
}
