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
    private readonly Dictionary<string, (ResolvedGameFile File, string FirstSegment)> archiveHints = new(StringComparer.Ordinal);
    private sealed record PhysicalHint(ResolvedGameFile File, (string Parent, string Name, string Full)[] Steps);
    private readonly Dictionary<string, PhysicalHint> physicalHints = new(StringComparer.Ordinal);

    /// <summary>One synchronous, read-only presentation build. Never share a batch across updates.</summary>
    public sealed class ReadBatch
    {
        private readonly GameFileSystem files;
        private readonly Dictionary<string, ResolvedGameFile?> results = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Directory, string Segment), string?> matches = [];
        private HashSet<(string Root, string Path)>? containedPaths;
        private Dictionary<ResolvedGameFile, GameFileVersion?>? physicalVersions;
        private HashSet<string>? checkedLinks;
        internal ReadBatch(GameFileSystem files) => this.files = files;
        internal string? Match(string dir, string segment, string relative) => matches.TryGetValue((dir, segment), out var match)
            ? match : matches[(dir, segment)] = MatchSegment(dir, segment, relative);

        // Most sprites and extension alternatives share directory prefixes. Reuse a successful
        // containment/link check only within this read-only build, and only under the same mount root.
        internal void CheckContainedPath(string root, string path)
        {
            containedPaths ??= [];
            if (containedPaths.Contains((root, path))) return;
            GameFileSystem.CheckContainedPath(root, path);
            containedPaths.Add((root, path));
        }

        public ResolvedGameFile? Resolve(string reference)
        {
            ObjectDisposedException.ThrowIf(files.disposed, files);
            if (results.TryGetValue(reference, out var result)) return result;
            // All extension alternatives share this ancestor. Prove it absent *this build* in
            // both higher mounts; if it exists (even as a link), use the ordinary resolver.
            if (files.archiveHints.TryGetValue(reference, out var hint) &&
                (files.TranslationFilesDirectory is not { } tr || Match(tr, hint.FirstSegment, reference) is null) &&
                Match(files.GameDirectory, hint.FirstSegment, reference) is null) result = hint.File;
            else if (files.physicalHints.TryGetValue(reference, out var physical) && VerifyPhysical(physical)) result = physical.File;
            else
            {
                result = files.Resolve(reference, this);
                if (result is { Layer: GameFileLayer.Archive } && !files.archiveHints.ContainsKey(reference))
                {
                    var path = GamePath.ParseReference(reference).Path; int end = path.IndexOf('\\', StringComparison.Ordinal);
                    if (end > 0)
                    {
                        if (files.archiveHints.Count == 1024) files.archiveHints.Clear();
                        files.archiveHints[reference] = (result, path[..end]);
                    }
                }
                // For an exact physical hit, remember only its already-validated spelling. Every
                // segment and potential higher mount is checked again in the next build. Extension
                // fallback and dialog-selected paths always use the general resolver.
                if (result is { PhysicalPath: not null, Layer: GameFileLayer.Loose or GameFileLayer.Translation } &&
                    !files.selectedFiles.ContainsKey(reference) && string.Equals(GamePath.ParseReference(reference).Path, result.Path, StringComparison.OrdinalIgnoreCase))
                {
                    var parent = result.Layer == GameFileLayer.Loose ? files.GameDirectory : files.TranslationFilesDirectory!;
                    var names = System.IO.Path.GetRelativePath(parent, result.PhysicalPath).Split(System.IO.Path.DirectorySeparatorChar);
                    var steps = new (string, string, string)[names.Length];
                    for (int i = 0; i < names.Length; i++)
                    {
                        var full = System.IO.Path.Combine(parent, names[i]); steps[i] = (parent, names[i], full); parent = full;
                    }
                    if (files.physicalHints.Count == 1024) files.physicalHints.Clear();
                    files.physicalHints[reference] = new(result, steps);
                }
            }
            return results[reference] = result;
        }
        private bool VerifyPhysical(PhysicalHint hint)
        {
            if (hint.File.Layer == GameFileLayer.Loose && files.TranslationFilesDirectory is { } tr &&
                (hint.Steps.Length == 1 || Match(tr, hint.Steps[0].Name, hint.File.Path) is not null)) return false;
            foreach (var (parent, name, full) in hint.Steps)
            {
                if (Match(parent, name, hint.File.Path) != full) return false; // missing, changed case or different winning mount
                VerifyLink(parent); VerifyLink(full);
            }
            return File.Exists(hint.File.PhysicalPath);
        }
        private void VerifyLink(string path)
        {
            checkedLinks ??= new(StringComparer.Ordinal);
            if (!checkedLinks.Contains(path)) { GamePath.CheckExistingLink(path); checkedLinks.Add(path); }
        }
        public GameFileVersion? VersionOf(ResolvedGameFile file)
        {
            if (file.PhysicalPath is null) return files.VersionOf(file);
            physicalVersions ??= new(ReferenceEqualityComparer.Instance);
            return physicalVersions.TryGetValue(file, out var version) ? version : physicalVersions[file] = files.VersionOf(file);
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
