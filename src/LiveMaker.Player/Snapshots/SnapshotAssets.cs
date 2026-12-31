using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace LiveMaker.Player.Snapshots;

// The worker receives the trusted mounts from the host. A snapshot never supplies a path
// for hashing or a new external translation/font source to register.
internal sealed class SnapshotAssets(GameOptions options, Func<GameFileSystem> current, SystemFontCatalog catalog)
{
    private const string CacheFile = "cache/snapshot-sha256.json";
    private readonly string game = current().GameDirectory;
    private readonly string translations = current().TranslationsDirectory;
    private readonly string[] fonts = catalog.FilePaths();
    private readonly string dataDirectory = current().DataDirectory ?? "";
    private readonly string? saveDirectory = current().SaveDirectory;
    private static readonly Lazy<string> Build = new(() => RuntimeFeature.IsDynamicCodeSupported
        ? string.Join('/', typeof(GameApplication).Module.ModuleVersionId, typeof(LmVm).Module.ModuleVersionId, typeof(MixerAudioHost).Module.ModuleVersionId,
            typeof(Raylib_cs.Raylib).Module.ModuleVersionId, typeof(FontStashSharp.FontSystem).Module.ModuleVersionId, typeof(MeltySynth.SoundFont).Module.ModuleVersionId)
        : Digest(Environment.ProcessPath!));
    private Dictionary<string, CachedDigest> cache = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> approved = new(StringComparer.OrdinalIgnoreCase);
    private bool loaded, dirty;
    private readonly Lock gate = new();

    // Copy mutable mount information on the game thread, before dispatching a hash worker.
    internal sealed record Mount(string Archive, string[] Packs);
    internal Mount CaptureMount()
    {
        var files = current();
        return new(Path.GetFileName(files.Archive?.Path) ?? "", files.AssetPacks.Select(p => p.Directory).ToArray());
    }
    internal SnapshotIdentity Measure(SnapshotLocale locale, AvailableLanguage[] languages, string[]? selectedFiles = null, Mount? mount = null)
    {
        // Serialize hash cache access, not the game thread. The first scan hashes the full
        // containers including unused volumes. Subsequent Windows scans read NTFS change times.
        lock (gate)
        {
            LoadCache();
            selectedFiles ??= [];
            foreach (var selected in selectedFiles) if (approved.Add(selected)) dirty = true;
            mount ??= CaptureMount();
            string gameHash = GameHash(selectedFiles, mount.Archive);
            var result = new SnapshotIdentity(PlayerHash(), gameHash, LocaleHash(locale, languages, mount.Packs), locale, selectedFiles); SaveCache(); return result;
        }
    }
    internal UiText? Check(SnapshotIdentity id, AvailableLanguage[] languages, Mount? mount = null)
    {
        lock (gate)
        {
            LoadCache();
            try { if (id.Player != PlayerHash()) return UiText.SnapWhyVersion; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return UiText.SnapWhyVersion; }
            mount ??= CaptureMount();
            try { if (LocaleHash(id.Locale, languages, mount.Packs) != id.Resources) return UiText.SnapWhyLocale; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return UiText.SnapWhyLocale; }
            try { if (id.SelectedFiles is null || !approved.IsSupersetOf(id.SelectedFiles) || GameHash(id.SelectedFiles, mount.Archive) != id.Game) return UiText.SnapWhyGame; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return UiText.SnapWhyGame; }
            SaveCache(); return null;
        }
    }
    private string PlayerHash() => DigestMap(writer =>
    {
        writer.Write(Build.Value);
        foreach (var path in LiveMaker.Media.Video.FfmpegLibraries.LoadedFiles) { writer.Write(Path.GetFileName(path)); writer.Write(Content(path)); }
        foreach (var relative in new[] { "raylib.dll", "runtimes/win-x64/native/raylib.dll" })
        {
            string path = Path.Combine(AppContext.BaseDirectory, relative);
            if (File.Exists(path)) { writer.Write(relative); writer.Write(Content(path)); }
        }
    });
    private string GameHash(string[] selectedFiles, string archive) => DigestMap(writer =>
    {
        writer.Write(archive); writer.Write(options.Encoding);
        foreach (var path in Tree(game, p => string.Equals(p, translations, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p, Path.Combine(game, "translations"), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p, Path.Combine(game, "lmplayer_data"), StringComparison.OrdinalIgnoreCase) ||
            dataDirectory.Length > 0 && string.Equals(p, dataDirectory, StringComparison.OrdinalIgnoreCase) ||
            saveDirectory is not null && string.Equals(p, saveDirectory, StringComparison.OrdinalIgnoreCase)))
        {
            string name = Path.GetRelativePath(game, path);
            if (name.Equals("save.dat", StringComparison.OrdinalIgnoreCase)) continue;
            writer.Write(name); writer.Write(Content(path));
        }
        foreach (var bank in MidiBank.Candidates(new(options.MidiBank, options.SoundFont, AppContext.BaseDirectory, game)).Where(c => File.Exists(c.Path)))
        { writer.Write(bank.Source); writer.Write(Content(bank.Path)); }
        foreach (var selected in selectedFiles) { writer.Write(selected); writer.Write(Content(selected)); }
    });
    private string LocaleHash(SnapshotLocale locale, AvailableLanguage[] languages, string[] packs) => DigestMap(writer =>
    {
        if (locale.Language is { } id)
        {
            var package = languages.FirstOrDefault(l => l.Language.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (package is null || !Directory.Exists(package.Directory)) throw new DirectoryNotFoundException();
            foreach (var path in Tree(package.Directory)) { writer.Write(Path.GetRelativePath(package.Directory, path)); writer.Write(Content(path)); }
        }
        foreach (var path in fonts) { writer.Write(Path.GetFileName(path)); writer.Write(Content(path)); }
        foreach (var directory in packs)
        {
            writer.Write("asset-pack:"); writer.Write(directory);
            foreach (var path in Tree(directory)) { writer.Write(Path.GetRelativePath(directory, path)); writer.Write(Content(path)); }
        }
    });
    private static IEnumerable<string> Tree(string directory, Func<string, bool>? skip = null)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
        {
            var attr = File.GetAttributes(path);
            if (attr.HasFlag(FileAttributes.ReparsePoint) || skip?.Invoke(path) == true) continue;
            if (!attr.HasFlag(FileAttributes.Directory)) yield return path;
            else foreach (var nested in Tree(path, skip)) yield return nested;
        }
    }
    private static string DigestMap(Action<BinaryWriter> write)
    {
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, true)) write(writer);
        return SnapshotFile.Hash(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length)));
    }
    private static string Digest(string path) { using var file = File.OpenRead(path); return Convert.ToHexStringLower(SHA256.HashData(file)); }
    private string Content(string path)
    {
        using var file = File.OpenRead(path);
        // Small files cost less to hash than to identify. Recent writes can share a volume's
        // timestamp tick; only reuse an older, stable observation for a large file.
        var stamp = file.Length >= 65536 ? FileStamp.Read(file) : null;
        if (stamp is { } s && cache.TryGetValue(path, out var known) && known is { Hash: not null } && known.Stamp == s) return known.Hash;
        var hash = Convert.ToHexStringLower(SHA256.HashData(file));
        if (stamp is { } updated) { cache[path] = new(updated, hash); dirty = true; }
        return hash;
    }

    private void LoadCache()
    {
        if (loaded || dataDirectory.Length == 0) return;
        loaded = true;
        try
        {
            var path = GamePath.GetContainedPath(dataDirectory, CacheFile);
            if (!File.Exists(path) || new FileInfo(path).Length > 32 << 20) return;
            using var stream = File.OpenRead(path);
            if (JsonSerializer.Deserialize(stream, AssetJson.Default.DigestIndex) is { Version: 1, Files: not null, Approved: not null } saved &&
                saved.Approved.All(p => !string.IsNullOrEmpty(p)))
            {
                cache = new(saved.Files, StringComparer.OrdinalIgnoreCase);
                approved = new(saved.Approved, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { /* A cold hash is sufficient. */ }
    }

    private void SaveCache()
    {
        if (!dirty || dataDirectory.Length == 0) return;
        string? temporary = null;
        try
        {
            var path = GamePath.GetContainedPath(dataDirectory, CacheFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.CreateNew)) JsonSerializer.Serialize(stream, new DigestIndex(1, cache, approved.ToArray()), AssetJson.Default.DigestIndex);
            File.Move(temporary, path, true); dirty = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* This index is optional. */ }
        finally { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); }
    }

    internal sealed record CachedDigest(FileStamp Stamp, string Hash);
    internal sealed record DigestIndex(int Version, Dictionary<string, CachedDigest> Files, string[] Approved);
    internal readonly record struct FileStamp(long Length, long ChangeTime, ulong Volume, Guid FileId)
    {
        [StructLayout(LayoutKind.Sequential)] private struct BasicInfo { public long Creation, Access, Write, Change; public uint Attributes; }
        [StructLayout(LayoutKind.Sequential)] private struct IdInfo { public ulong Volume; public Guid Id; }
        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", ExactSpelling = true)]
        private static extern bool Basic(SafeFileHandle file, int kind, out BasicInfo info, uint size);
        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", ExactSpelling = true)]
        private static extern bool Id(SafeFileHandle file, int kind, out IdInfo info, uint size);
        internal static FileStamp? Read(FileStream file) => OperatingSystem.IsWindows() &&
            Basic(file.SafeFileHandle, 0, out var basic, (uint)Marshal.SizeOf<BasicInfo>()) && basic.Change > 0 && basic.Change < DateTime.UtcNow.AddSeconds(-2).ToFileTimeUtc() &&
            Id(file.SafeFileHandle, 18, out var id, (uint)Marshal.SizeOf<IdInfo>()) && id.Id != Guid.Empty
            ? new(file.Length, basic.Change, id.Volume, id.Id) : null;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SnapshotAssets.DigestIndex))]
internal sealed partial class AssetJson : JsonSerializerContext;
