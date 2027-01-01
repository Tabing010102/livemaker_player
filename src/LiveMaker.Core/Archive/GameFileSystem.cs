using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Localization;

namespace LiveMaker.Core.Archive;

public enum GameFileLayer
{
    Translation,
    AssetPack,
    Loose,
    Archive,
    Memory,
    Save,
}

public sealed record ResolvedGameFile(string Path, string? Label, GameFileLayer Layer,
    string? PhysicalPath = null, VfEntry? ArchiveEntry = null)
{
    internal GameFileData? Data { get; init; }
    internal object? SaveMount { get; init; }
    public bool IsFrameSequence { get; init; }
}

/// <summary>Translation files, loose files and VF data, plus isolated mem: and save: mounts.</summary>
public sealed partial class GameFileSystem : IDisposable
{
    private readonly ConcurrentDictionary<string, GameFileData> memory = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, GameFileData> translations = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> selectedFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AssetPackMount> assetPacks = [];
    private readonly List<(AssetPackMount Mount, MediaOverrideIndex Index)> assetIndexes = [];
    private MediaOverrideIndex? translationMediaIndex;
    private MediaOverrideManifest translationMediaManifest = MediaOverrideManifest.Default;
    private Func<string, byte[]?>? readSave;
    private Func<string, SaveResource?>? lookupSave;
    internal readonly record struct SaveResource(GameFileData? Data);
    private object saveMount = new();
    private Action<string, byte[]>? writeSave;
    private bool disposed;

    private GameFileSystem(string directory, VfArchive? archive, string? language, string? saveDirectory, string? translationsDirectory, string? dataDirectory)
    {
        GameDirectory = System.IO.Path.GetFullPath(directory);
        Archive = archive;
        TranslationSources = new(translationsDirectory ?? System.IO.Path.Combine(GameDirectory, "translations"));
        HasTranslationsOverride = translationsDirectory is not null;
        SetLanguage(language);
        SaveDirectory = saveDirectory == null ? null : System.IO.Path.GetFullPath(saveDirectory);
        DataDirectory = dataDirectory == null ? SaveDirectory : System.IO.Path.GetFullPath(dataDirectory);
        ExcludedDirectories = BuildExcludedDirectories(GameDirectory, DataDirectory, SaveDirectory);
        if (SaveDirectory != null)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(System.IO.Path.TrimEndingDirectorySeparator(SaveDirectory),
                    System.IO.Path.TrimEndingDirectorySeparator(GameDirectory), comparison) ||
                GameDirectory.StartsWith(System.IO.Path.TrimEndingDirectorySeparator(SaveDirectory) + System.IO.Path.DirectorySeparatorChar, comparison))
            {
                throw new ArgumentException("Save directory must be separate from the game directory tree.", nameof(saveDirectory));
            }
        }
    }

    public string GameDirectory { get; }
    public TranslationSources TranslationSources { get; }
    public string TranslationsDirectory => TranslationSources.BuiltIn;
    public bool HasTranslationsOverride { get; }
    public string? Language { get; private set; }
    public string? TranslationFilesDirectory { get; private set; }
    public long TranslationRevision { get; private set; }
    public long MediaRevision { get; private set; }
    public string? SaveDirectory { get; }
    public string? DataDirectory { get; }
    private string[] ExcludedDirectories { get; }
    internal string[] SelectedPaths => selectedFiles.Keys.Order(StringComparer.Ordinal).ToArray();
    public VfArchive? Archive { get; }
    public IReadOnlyList<AssetPackMount> AssetPacks => assetPacks.AsReadOnly();

    /// <summary>Owns any opened archive. A directory with only loose files is also supported.</summary>
    public static GameFileSystem Open(string source, string? language = null, string? saveDirectory = null,
        Encoding? encoding = null, long volumeSize = VfArchive.DefaultVolumeSize, string? translationsDirectory = null, string? dataDirectory = null)
    {
        var isDirectory = Directory.Exists(source);
        var directory = isDirectory ? source : System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(source))!;
        var archive = isDirectory ? VfArchive.TryOpenDirectory(source, encoding, volumeSize) : VfArchive.Open(source, encoding, volumeSize);
        try
        {
            return new GameFileSystem(directory, archive, language, saveDirectory, translationsDirectory, dataDirectory);
        }
        catch
        {
            archive?.Dispose();
            throw;
        }
    }

    public bool Exists(string reference) => Resolve(reference) != null;

    /// <summary>Expose only a file explicitly selected by the host's open-file dialog, read-only.</summary>
    public string MountSelectedFile(string physicalPath)
    {
        var full = System.IO.Path.GetFullPath(physicalPath);
        if (!File.Exists(full)) throw new FileNotFoundException("Selected file does not exist.", full);
        selectedFiles[full] = full; mountGeneration++; return full;
    }

    public IReadOnlyList<string> EnumerateResourcePaths() => ResourcePathNames().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Test the mounted directory without opening payloads or sorting the whole catalog.</summary>
    public bool AnyResourcePath(Func<string, bool> matches) => ResourcePathNames().Any(matches);

    private IEnumerable<string> ResourcePathNames()
    {
        foreach (string path in translations.Keys) yield return path;
        if (Archive is not null) foreach (var entry in Archive.ActiveEntries) yield return entry.Name;
        foreach (var root in new[] { GameDirectory, TranslationFilesDirectory })
            if (root is not null && Directory.Exists(root))
                foreach (var path in EnumerateFiles(root, root == GameDirectory ? ExcludedDirectories : []))
                    yield return GamePath.LogicalSpelling(System.IO.Path.GetRelativePath(root, path)).Replace('/', '\\');
    }

    public string LanguageDirectory(string language) => TranslationSources.ResolveDirectory(language);

    /// <summary>Switches the read-only mount and discards generated overrides, including the previous name table.</summary>
    public void SetLanguage(string? language)
    {
        string? package = language is null ? null : LanguageDirectory(language);
        var directory = package is null ? null : File.Exists(Path.Combine(package, "assets.json")) && !File.Exists(Path.Combine(package, "manifest.json")) && !Directory.Exists(Path.Combine(package, "files"))
            ? Path.GetFullPath(package) : GamePath.GetContainedPath(package, "files");
        var index = directory is null ? null : new MediaOverrideIndex(directory);
        var manifest = ReadMediaManifest(language is null ? null : Path.GetDirectoryName(directory));
        Language = language; TranslationFilesDirectory = directory;
        translationMediaIndex = index; translationMediaManifest = manifest;
        translations.Clear(); mountGeneration++; translationMount = new(); TranslationRevision++; MediaRevision++;
    }

    public void MountSaveResources(Func<string, byte[]?> read, Action<string, byte[]> write)
    { readSave = read; writeSave = write; lookupSave = null; saveMount = new(); mountGeneration++; }
    internal void MountSaveResources(Func<string, SaveResource?> lookup, Func<string, byte[]?> read, Action<string, byte[]> write)
    { MountSaveResources(read, write); lookupSave = lookup; }
    internal Dictionary<string, byte[]> CaptureMemory() => memory.ToDictionary(p => p.Key, p => p.Value.View.ToArray(), StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, byte[]> FreezeMemory() => memory.ToDictionary(p => p.Key, p => p.Value.FrozenBytes, StringComparer.OrdinalIgnoreCase);
    internal void RestoreMemory(IReadOnlyDictionary<string, byte[]> snapshot)
    {
        memory.Clear();
        foreach (var (name, bytes) in snapshot) memory[name] = new(bytes.ToArray());
        memoryGeneration++;
    }
    public void SetTranslationOverride(string reference, byte[] data)
    {
        translations[GamePath.Normalize(reference)] = new(data.ToArray()); mountGeneration++; TranslationRevision++;
    }

    public string MountAssetPack(string directory)
    {
        string root = Path.GetFullPath(directory);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        string files = Directory.Exists(Path.Combine(root, "files")) ? Path.Combine(root, "files") : root;
        bool hasManifest = File.Exists(Path.Combine(root, "assets.json"));
        bool hasMedia = Directory.EnumerateFiles(files, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Any(path => MediaOverrideIndex.Category(Path.GetExtension(path)) is not null);
        if (!hasManifest && !hasMedia) throw new InvalidDataException($"Not a valid media pack folder: {root}");
        var existing = assetPacks.FirstOrDefault(p => string.Equals(p.Directory, root, PathComparison));
        if (existing is not null) return existing.Id;
        var manifest = hasManifest ? MediaOverrideManifest.Read(GamePath.GetContainedPath(root, "assets.json")) : MediaOverrideManifest.Default;
        string id = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        for (int n = 2; assetPacks.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)); n++) id = Path.GetFileName(root) + "#" + n;
        var mount = new AssetPackMount(id, root, files, manifest);
        var index = new MediaOverrideIndex(files);
        assetPacks.Add(mount); assetIndexes.Add((mount, index)); mountGeneration++; MediaRevision++;
        return id;
    }

    public bool UnmountAssetPack(string id)
    {
        int index = assetPacks.FindIndex(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        assetPacks.RemoveAt(index); assetIndexes.RemoveAt(index); mountGeneration++; MediaRevision++; return true;
    }

    public void ClearAssetPacks()
    {
        if (assetPacks.Count == 0) return;
        assetPacks.Clear(); assetIndexes.Clear(); mountGeneration++; MediaRevision++;
    }

    public void ReloadAssetPacks()
    {
        var indexes = assetPacks.Select(p => (p, new MediaOverrideIndex(p.FilesDirectory))).ToArray();
        translationMediaIndex = TranslationFilesDirectory is null ? null : new MediaOverrideIndex(TranslationFilesDirectory);
        assetIndexes.Clear(); assetIndexes.AddRange(indexes);
        mountGeneration++; MediaRevision++;
    }

    public MediaFitMode GetMediaFit(string reference)
    {
        string path = GamePath.ParseReference(reference).Path;
        if (MediaOverrideIndex.Category(Path.GetExtension(path)) is { } category)
            foreach (var (mount, index) in assetIndexes)
                if (index.TryResolveNormalized(path, category, out _)) return mount.Manifest.Overrides.GetValueOrDefault(path, mount.Manifest.DefaultFit);
        return translationMediaManifest.Overrides.GetValueOrDefault(path, translationMediaManifest.DefaultFit);
    }

    public bool IsMediaOverride(string reference) => Resolve(reference) is { Layer: GameFileLayer.Translation or GameFileLayer.AssetPack };

    public ResolvedGameFile? ResolveOriginal(string reference) => ResolveOriginal(reference, null);
    internal ResolvedGameFile? ResolveOriginal(string reference, ReadBatch? batch)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var parsed = ParseRequest(reference, batch is not null);
        if (parsed.Prefix is not "") return null;
        if (FindPhysical(GameDirectory, parsed.Candidates, parsed.Label, GameFileLayer.Loose, batch: batch, excluded: ExcludedDirectories) is { } physical) return physical;
        foreach (var candidate in parsed.Candidates)
            if (Archive?.FindEntry(candidate) is { } entry) return new(entry.Name, parsed.Label, GameFileLayer.Archive, ArchiveEntry: entry);
        return null;
    }

    public FrameSequenceDocument ReadFrameSequence(ResolvedGameFile resolved)
    {
        if (!resolved.IsFrameSequence || resolved.PhysicalPath is null) throw new InvalidDataException("Resource is not a frame sequence.");
        return FrameSequenceFormat.Read(resolved.PhysicalPath);
    }

    public MediaFrameInfo? ReadImageInfo(ResolvedGameFile resolved, Encoding encoding)
    {
        if (resolved.IsFrameSequence)
        {
            var sequence = ReadFrameSequence(resolved);
            return new(sequence.Width, sequence.Height, sequence.Frames.Count, sequence.Frames.Select(f => Math.Max(1, f.DelayMs)).ToArray());
        }
        byte[] data = ReadAllBytes(resolved);
        if (data.AsSpan().StartsWith("Gale"u8))
        {
            var metadata = GalDecoder.ReadMetadata(data, encoding);
            return new(metadata.Width, metadata.Height, metadata.Frames.Count, metadata.Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray());
        }
        try
        {
            var image = StandardImageCodec.Decode(data);
            return MediaFrameInfo.Still(image.Width, image.Height);
        }
        catch (InvalidDataException) { return null; }
    }

    public ResolvedGameFile? Resolve(string reference) => Resolve(reference, null);
    private ResolvedGameFile? Resolve(string reference, ReadBatch? batch)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (selectedFiles.TryGetValue(reference, out var selected))
            return File.Exists(selected) ? new(reference, null, GameFileLayer.Loose, selected) : null;
        var parsed = ParseRequest(reference, batch is not null);
        var (prefix, path, _, candidates, media) = parsed;
        if (prefix == "mem:")
        {
            foreach (var candidate in candidates)
                if (memory.TryGetValue(candidate, out var data)) return new(prefix + candidate, parsed.Label, GameFileLayer.Memory) { Data = data };
            return null;
        }
        if (prefix == "save:")
        {
            foreach (var candidate in candidates)
            {
                string key = prefix + candidate;
                if (lookupSave is not null)
                {
                    if (lookupSave(key) is { } saved) return new(key, parsed.Label, GameFileLayer.Save) { Data = saved.Data, SaveMount = saveMount };
                }
                else if (readSave?.Invoke(key) is not null) return new(key, parsed.Label, GameFileLayer.Save) { SaveMount = saveMount };
            }
            return FindPhysical(SaveDirectory, candidates, parsed.Label, GameFileLayer.Save, prefix, batch);
        }
        foreach (var candidate in candidates)
            if (translations.TryGetValue(candidate, out var data)) return new(candidate, parsed.Label, GameFileLayer.Translation) { Data = data };
        if (media is { } category)
        {
            foreach (var (_, index) in assetIndexes)
                if (Indexed(index, GameFileLayer.AssetPack) is { } replacement) return replacement;
            if (translationMediaIndex is { } translation && Indexed(translation, GameFileLayer.Translation) is { } translated) return translated;

            ResolvedGameFile? Indexed(MediaOverrideIndex index, GameFileLayer layer)
            {
                if (!index.TryResolveNormalized(path, category, out var match)) return null;
                if (batch is null) return new(match.Relative, parsed.Label, layer, match.Physical) { IsFrameSequence = match.Frames };
                // An index chooses spelling and extension priority, never authority to traverse a stale path.
                if (layer == GameFileLayer.Translation && !path.Equals(match.Relative, StringComparison.OrdinalIgnoreCase) &&
                    batch.Find(index.Root, path, parsed.Label, layer) is { } exact) return exact;
                return batch.Find(index.Root, match.Relative, parsed.Label, layer, indexed: true, frames: match.Frames);
            }
        }
        var physical = FindPhysical(TranslationFilesDirectory, candidates, parsed.Label, GameFileLayer.Translation, batch: batch) ??
            FindPhysical(GameDirectory, candidates, parsed.Label, GameFileLayer.Loose, batch: batch, excluded: ExcludedDirectories);
        if (physical != null)
        {
            return physical;
        }
        foreach (var candidate in candidates)
        {
            if (Archive?.FindEntry(candidate) is { } entry)
            {
                return new ResolvedGameFile(entry.Name, parsed.Label, GameFileLayer.Archive, ArchiveEntry: entry);
            }
        }
        return null;
    }

    public byte[] ReadAllBytes(string reference)
    {
        var resolved = Resolve(reference) ?? throw new FileNotFoundException("Game resource not found.", reference);
        return ReadAllBytes(resolved);
    }

    /// <summary>Reads a just-resolved resource without repeating the live-override lookup.</summary>
    public byte[] ReadAllBytes(ResolvedGameFile resolved)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (resolved.Data is { } data) return data.View.ToArray();
        if (resolved.IsFrameSequence) throw new InvalidDataException("A frame sequence directory must be read with ReadFrameSequence().");
        return resolved.Layer switch
        {
            GameFileLayer.Memory => memory[SplitPrefix(resolved.Path).Path].View.ToArray(),
            GameFileLayer.Archive => Archive!.Read(resolved.ArchiveEntry!),
            GameFileLayer.Save when resolved.PhysicalPath is null => readSave!(resolved.Path)!.ToArray(),
            GameFileLayer.Translation when resolved.PhysicalPath is null => translations[resolved.Path].View.ToArray(),
            _ => File.ReadAllBytes(resolved.PhysicalPath!),
        };
    }

    /// <summary>Immutable for the caller's lifetime. Player-owned payloads share their resolved snapshot.</summary>
    public ReadOnlyMemory<byte> ReadView(ResolvedGameFile resolved)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return resolved.Data?.View ?? ReadAllBytes(resolved);
    }

    public Stream OpenRead(string reference)
    {
        var resolved = Resolve(reference) ?? throw new FileNotFoundException("Game resource not found.", reference);
        if (resolved.Data is { } data) return data.OpenRead();
        if (resolved.IsFrameSequence) throw new InvalidDataException("A frame sequence directory cannot be opened as a stream.");
        return resolved.Layer switch
        {
            GameFileLayer.Archive => new MemoryStream(Archive!.Read(resolved.ArchiveEntry!), writable: false),
            GameFileLayer.Save when resolved.PhysicalPath is null => new MemoryStream(readSave!(resolved.Path)!, writable: false),
            _ => File.OpenRead(resolved.PhysicalPath!),
        };
    }

    /// <summary>Only mem: and an explicitly mounted player save directory accept writes.</summary>
    public void WriteAllBytes(string reference, ReadOnlySpan<byte> data)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var parsed = GamePath.ParseReference(reference);
        if (parsed.Label != null)
        {
            throw new ArgumentException("A writable resource cannot have a script label.", nameof(reference));
        }
        var (prefix, path) = SplitPrefix(parsed.Path);
        if (path.Length == 0)
        {
            throw new ArgumentException("A writable resource needs a filename.", nameof(reference));
        }
        if (prefix == "mem:")
        {
            memory[path] = new(data.ToArray()); memoryGeneration++;
            return;
        }
        if (prefix != "save:")
        {
            throw new UnauthorizedAccessException("Game files are read-only. Use mem: or save: for player-owned data.");
        }
        if (writeSave is not null) { writeSave(prefix + path, data.ToArray()); mountGeneration++; return; }
        if (SaveDirectory == null)
        {
            throw new InvalidOperationException("No player save directory has been mounted.");
        }
        var target = ResolvePhysicalPath(SaveDirectory, path, allowMissing: true)!;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, data.ToArray());
        mountGeneration++;
    }

    public bool RemoveMemoryFile(string path)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var parsed = GamePath.ParseReference(path);
        var (prefix, relative) = SplitPrefix(parsed.Path);
        if (prefix != "mem:" || parsed.Label != null)
        {
            throw new ArgumentException("Expected a mem: resource without a label.", nameof(path));
        }
        if (!memory.TryRemove(relative, out _)) return false;
        memoryGeneration++;
        return true;
    }

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            Archive?.Dispose();
            memory.Clear();
        }
    }

    private static ResolvedGameFile? FindPhysical(string? root, string[] candidates,
        string? label, GameFileLayer layer, string prefix = "", ReadBatch? batch = null, string[]? excluded = null)
    {
        if (root == null)
        {
            return null;
        }
        foreach (var candidate in candidates)
        {
            if (batch is not null)
            {
                if (batch.Find(root, candidate, label, layer, prefix) is { } result) return result;
                continue;
            }
            var path = ResolvePhysicalPath(root, candidate);
            if (path != null)
            {
                if (excluded is not null && IsExcluded(path, excluded)) continue;
                var relative = GamePath.Normalize(System.IO.Path.GetRelativePath(root, path));
                return new ResolvedGameFile(prefix + relative, label, layer, path);
            }
        }
        return null;
    }

    private static string? ResolvePhysicalPath(string root, string relative, bool allowMissing = false)
    {
        var normalized = GamePath.Normalize(relative);
        if (normalized.Length == 0)
        {
            return null;
        }
        // Resolve each segment ordinally even on case-sensitive hosts; enumerate afresh for live overrides.
        var current = root;
        foreach (var segment in normalized.Split('\\'))
        {
            var match = MatchSegment(current, segment, relative);
            if (match is null && !allowMissing)
            {
                return null;
            }
            current = match ?? System.IO.Path.Combine(current, segment);
            CheckContainedPath(root, current);
        }
        return allowMissing || File.Exists(current) ? current : null;
    }

    private static void CheckContainedPath(string root, string path) =>
        GamePath.GetContainedPath(root, System.IO.Path.GetRelativePath(root, path));

    private static string[] BuildExcludedDirectories(string gameDirectory, string? dataDirectory, string? saveDirectory)
    {
        var roots = new List<string> { Path.Combine(gameDirectory, "lmplayer_data") };
        if (dataDirectory is not null) roots.Add(Path.TrimEndingDirectorySeparator(dataDirectory));
        if (saveDirectory is not null) roots.Add(Path.TrimEndingDirectorySeparator(saveDirectory));
        return roots.Distinct(PathComparer).ToArray();
    }

    private IEnumerable<string> EnumerateFiles(string root, IReadOnlyCollection<string> excluded)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(root, "*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (excluded.Any(ex => IsSameOrChild(ex, path))) continue;
            if (Directory.Exists(path))
            {
                foreach (string nested in EnumerateFiles(path, excluded)) yield return nested;
            }
            else yield return path;
        }
    }

    // Both inputs are already absolute: mount construction canonicalizes the exclusions and
    // the enumerator supplies the physical spelling. Check the boundary without rebuilding paths.
    private static bool IsExcluded(string path, string[] excluded)
    {
        foreach (var root in excluded)
            if (path.StartsWith(root, PathComparison) && (path.Length == root.Length || path[root.Length] == Path.DirectorySeparatorChar)) return true;
        return false;
    }

    private static bool IsSameOrChild(string root, string path)
    {
        string normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string normalizedPath = Path.GetFullPath(path);
        return string.Equals(normalizedRoot, Path.TrimEndingDirectorySeparator(normalizedPath), PathComparison) ||
            normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, PathComparison);
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string? MatchSegment(string directory, string segment, string relative)
    {
        if (!Directory.Exists(directory)) return null;
        string? match = null;
        // A macOS volume may return decomposed names even when the game requested composed kana.
        // The managed search pattern compares UTF-16 before we can normalize the directory entry.
        bool normalize = OperatingSystem.IsMacOS() && !Ascii.IsValid(segment);
        if (normalize) segment = segment.Normalize();
        var pattern = normalize ? "*" : segment;
        foreach (var path in Directory.EnumerateFileSystemEntries(directory, pattern, MatchOptions))
        {
            var name = System.IO.Path.GetFileName(path);
            if (!string.Equals(normalize ? name.Normalize() : name, segment, StringComparison.OrdinalIgnoreCase)) continue;
            if (match is not null) throw new IOException($"Ambiguous case-insensitive game path: {relative}");
            match = path;
        }
        return match;
    }
    private static readonly EnumerationOptions MatchOptions = new()
        { MatchType = MatchType.Simple, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0, IgnoreInaccessible = false };

    private static IEnumerable<string> Candidates(string path)
    {
        yield return path;
        if (path.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)) yield return path[..^4] + ".lsc";
        if (path.EndsWith(".gal", StringComparison.OrdinalIgnoreCase))
        {
            yield return path[..^4] + ".png";
            yield return path[..^4] + ".jpg";
            yield return path[..^4] + ".bmp";
        }
    }

    private static MediaOverrideManifest ReadMediaManifest(string? packageDirectory)
    {
        if (packageDirectory is null) return MediaOverrideManifest.Default;
        string assets = Path.Combine(packageDirectory, "assets.json");
        if (File.Exists(assets))
        {
            try { return MediaOverrideManifest.Read(assets); }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException or ArgumentException) { return MediaOverrideManifest.Default; }
        }
        string manifest = Path.Combine(packageDirectory, "manifest.json");
        if (!File.Exists(manifest)) return MediaOverrideManifest.Default;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(manifest));
            var root = json.RootElement;
            var mode = MediaFitModeParser.Parse(root.TryGetProperty("defaultFit", out var fit) ? fit.GetString() : null);
            var overrides = new Dictionary<string, MediaFitMode>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("overrides", out var values) && values.ValueKind == JsonValueKind.Object)
                foreach (var item in values.EnumerateObject()) overrides[GamePath.Normalize(item.Name)] = MediaFitModeParser.Parse(item.Value.GetString(), mode);
            return new(1, mode, overrides);
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException or ArgumentException) { return MediaOverrideManifest.Default; }
    }

    private static (string Prefix, string Path) SplitPrefix(string path)
    {
        var colon = path.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? ("", path) : (path[..(colon + 1)], path[(colon + 1)..]);
    }
}
