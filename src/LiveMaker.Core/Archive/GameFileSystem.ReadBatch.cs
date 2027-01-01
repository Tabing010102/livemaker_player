using System.Collections.Concurrent;
using System.IO.Enumeration;

namespace LiveMaker.Core.Archive;

/// <summary>The identity of a resolved payload, not of the script's requested name.</summary>
public readonly record struct GameFileVersion(object Mount, GameFileLayer Layer, string Path, long Revision, long Length = 0, bool CompareContent = false)
{
    public bool Equals(GameFileVersion other) => ReferenceEquals(Mount, other.Mount) && Layer == other.Layer && Revision == other.Revision && Length == other.Length &&
        CompareContent == other.CompareContent && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(Mount, Layer, Path is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Path), Revision, Length, CompareContent);
}

public sealed partial class GameFileSystem
{
    private readonly object mountId = new();
    private object translationMount = new();
    private long memoryGeneration, mountGeneration;
    private readonly Stack<ReadState> readPool = new(2);
    // Only syntax survives a frame. Never reuse winners, misses or link checks across frames.
    private readonly ConcurrentDictionary<string, Request> requests = new(StringComparer.Ordinal);
    private readonly record struct Request(string Prefix, string Path, string? Label, string[] Candidates, MediaCategory? Category);
    private Request ParseRequest(string reference, bool cache)
    {
        if (cache && requests.TryGetValue(reference, out var known)) return known;
        var parsed = GamePath.ParseReference(reference);
        var (prefix, path) = SplitPrefix(parsed.Path);
        var request = new Request(prefix, path, parsed.Label, Candidates(path).ToArray(),
            prefix == "" ? MediaOverrideIndex.Category(Path.GetExtension(path)) : null);
        if (cache)
        {
            if (requests.Count >= 1024) requests.Clear();
            requests.TryAdd(reference, request);
        }
        return request;
    }

    private readonly record struct Child(string Name, string FullPath, bool IsDirectory, bool IsReparsePoint,
        long Length, long LastWriteTimeUtc, bool Ambiguous = false);

    private sealed class ReadState
    {
        internal readonly Dictionary<string, ResolvedGameFile?> Results = new(StringComparer.Ordinal);
        internal readonly Dictionary<ResolvedGameFile, GameFileVersion?> Versions = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, bool> roots = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, Child>> directories = new(StringComparer.Ordinal);
        private readonly List<Dictionary<string, Child>> maps = [];
        internal int DirectoryCount => directories.Count;

        internal void Clear()
        {
            Results.Clear(); Versions.Clear(); roots.Clear();
            foreach (var map in directories.Values) map.Clear();
            directories.Clear();
        }

        private Dictionary<string, Child> Snapshot(string directory)
        {
            if (directories.TryGetValue(directory, out var cached)) return cached;
            if (maps.Count == directories.Count) maps.Add(new(StringComparer.OrdinalIgnoreCase));
            var map = maps[directories.Count];
            try
            {
                var children = new FileSystemEnumerable<Child>(directory, static (ref FileSystemEntry entry) =>
                    new(entry.FileName.ToString(), entry.ToFullPath(), entry.IsDirectory,
                        (entry.Attributes & FileAttributes.ReparsePoint) != 0, entry.Length, entry.LastWriteTimeUtc.Ticks), MatchOptions);
                foreach (var child in children)
                {
                    string key = GamePath.LogicalSpelling(child.Name);
                    if (!map.TryAdd(key, child)) map[key] = child with { Ambiguous = true };
                }
            }
            catch { map.Clear(); throw; } // Never publish a partial listing.
            directories.Add(directory, map);
            return map;
        }

        internal Child? Find(string root, string relative, bool directory)
        {
            if (relative.Length == 0) return null;
            if (!roots.TryGetValue(root, out bool exists))
            {
                var attributes = new DirectoryInfo(root).Attributes;
                if (attributes != (FileAttributes)(-1)) GamePath.CheckLink(root, (attributes & FileAttributes.ReparsePoint) != 0);
                roots[root] = exists = attributes != (FileAttributes)(-1) && (attributes & FileAttributes.Directory) != 0;
            }
            if (!exists) return null;
            // ParseReference and the media index supply normalized relative paths. Only descend
            // through actual direct children; never combine a caller's segment with the root.
            var path = relative.AsSpan();
            var parent = root;
            foreach (var range in path.Split('\\'))
            {
                var children = Snapshot(parent).GetAlternateLookup<ReadOnlySpan<char>>();
                if (!children.TryGetValue(path[range], out var child)) return null;
                if (child.Ambiguous) throw new IOException($"Ambiguous case-insensitive game path: {relative}");
                GamePath.CheckLink(child.FullPath, child.IsReparsePoint);
                if (range.End.Value == path.Length) return child.IsDirectory == directory ? child : null;
                if (!child.IsDirectory) return null;
                parent = child.FullPath;
            }
            return null;
        }
    }

    /// <summary>One synchronous frame. Only the storage is pooled; a returned lease stays disposed.</summary>
    public sealed class ReadBatch : IDisposable
    {
        private readonly GameFileSystem files;
        private ReadState? state;
        private long memory, mounts;
        internal ReadBatch(GameFileSystem files)
        {
            this.files = files;
            lock (files.readPool) state = files.readPool.TryPop(out var pooled) ? pooled : new();
            memory = files.memoryGeneration; mounts = files.mountGeneration;
        }

        private ReadState Current
        {
            get
            {
                ObjectDisposedException.ThrowIf(state is null, this);
                ObjectDisposedException.ThrowIf(files.disposed, files);
                if (mounts != files.mountGeneration) { state.Clear(); mounts = files.mountGeneration; }
                if (memory != files.memoryGeneration) { state.Results.Clear(); memory = files.memoryGeneration; }
                return state;
            }
        }

        internal int DirectoryCount => Current.DirectoryCount;
        internal bool BelongsTo(GameFileSystem? owner) => ReferenceEquals(files, owner);

        public ResolvedGameFile? Resolve(string reference)
        {
            var current = Current;
            // A callback-backed save store can also change through its own editing API.
            if (files.readSave is not null && reference.StartsWith("save:", StringComparison.OrdinalIgnoreCase))
                return files.Resolve(reference, this);
            if (current.Results.TryGetValue(reference, out var result)) return result;
            return current.Results[reference] = files.Resolve(reference, this);
        }

        internal ResolvedGameFile? Find(string root, string candidate, string? label, GameFileLayer layer,
            string prefix = "", bool indexed = false, bool frames = false)
        {
            var current = Current;
            if (current.Find(root, candidate, frames) is not { } child) return null;
            if (layer == GameFileLayer.Loose && IsExcluded(child.FullPath, files.ExcludedDirectories)) return null;
            string relative = indexed ? candidate : GamePath.LogicalSpelling(child.FullPath.AsSpan(root.Length)
                .TrimStart(Path.DirectorySeparatorChar).ToString()).Replace('/', '\\');
            var result = new ResolvedGameFile(prefix + relative, label, layer, child.FullPath) { IsFrameSequence = frames };
            if (!frames) current.Versions[result] = new(layer == GameFileLayer.Translation ? files.translationMount : files.mountId,
                layer, child.FullPath, child.LastWriteTimeUtc, child.Length, CompareContent: layer == GameFileLayer.Save);
            return result;
        }

        public GameFileVersion? VersionOf(ResolvedGameFile file)
        {
            var current = Current;
            if (file.PhysicalPath is null) return files.VersionOf(file);
            return current.Versions.TryGetValue(file, out var version) ? version : current.Versions[file] = files.VersionOf(file);
        }

        public void Dispose()
        {
            if (state is not { } returned) return;
            state = null;
            returned.Clear();
            lock (files.readPool) if (!files.disposed && files.readPool.Count < 2) files.readPool.Push(returned);
        }
    }
    public ReadBatch BeginReadBatch() => new(this);

    /// <summary>Null means the mount has no reliable revision: read afresh.</summary>
    public GameFileVersion? VersionOf(ResolvedGameFile file)
    {
        object mountIdForLayer = file.Layer == GameFileLayer.Translation ? translationMount : mountId;
        if (file.Data is { } data) return new(file.SaveMount ?? mountIdForLayer, file.Layer, file.Path, data.Revision);
        if (file.ArchiveEntry is not null) return new(mountId, file.Layer, file.Path, 0);
        if (file.IsFrameSequence && file.PhysicalPath is { } sequence)
        {
            string manifest = Path.Combine(sequence, "frames.json");
            var info = new FileInfo(manifest);
            if (!info.Exists) return null;
            long revision = info.LastWriteTimeUtc.Ticks ^ MediaRevision;
            return new(mountIdForLayer, file.Layer, manifest, revision, info.Length, CompareContent: false);
        }
        if (file.PhysicalPath is { } path)
        {
            var info = new FileInfo(path);
            return info.Exists ? new(mountIdForLayer, file.Layer, path, info.LastWriteTimeUtc.Ticks, info.Length, CompareContent: file.Layer == GameFileLayer.Save) : null;
        }
        if (file.SaveMount is { } mount) return new(mount, file.Layer, file.Path, 0, CompareContent: true);
        return file.Layer == GameFileLayer.Translation ? new(mountId, file.Layer, file.Path, TranslationRevision) : null;
    }
}
