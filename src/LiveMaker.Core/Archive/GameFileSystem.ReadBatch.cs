namespace LiveMaker.Core.Archive;

/// <summary>The identity of a resolved payload, not of the script's requested name.</summary>
public readonly record struct GameFileVersion(object Mount, GameFileLayer Layer, string Path, long Revision, long Length = 0);

public sealed partial class GameFileSystem
{
    private readonly object mountId = new();
    private readonly Dictionary<string, (ResolvedGameFile File, string FirstSegment)> archiveHints = new(StringComparer.Ordinal);

    /// <summary>One synchronous, read-only presentation build. Never share a batch across updates.</summary>
    public sealed class ReadBatch
    {
        private readonly GameFileSystem files;
        private readonly Dictionary<string, ResolvedGameFile?> results = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Directory, string Segment), string?> matches = [];
        internal ReadBatch(GameFileSystem files) => this.files = files;
        internal string? Match(string dir, string segment, string relative) => matches.TryGetValue((dir, segment), out var match)
            ? match : matches[(dir, segment)] = MatchSegment(dir, segment, relative);

        public ResolvedGameFile? Resolve(string reference)
        {
            ObjectDisposedException.ThrowIf(files.disposed, files);
            if (results.TryGetValue(reference, out var result)) return result;
            // All extension alternatives share this ancestor. Prove it absent *this build* in
            // both higher mounts; if it exists (even as a link), use the ordinary resolver.
            if (files.archiveHints.TryGetValue(reference, out var hint) &&
                (files.TranslationFilesDirectory is not { } tr || Match(tr, hint.FirstSegment, reference) is null) &&
                Match(files.GameDirectory, hint.FirstSegment, reference) is null) result = hint.File;
            else
            {
                result = files.Resolve(reference, this);
                if (result is { Layer: GameFileLayer.Archive } && result.Path.IndexOf('\\', StringComparison.Ordinal) is > 0 and var end && !files.archiveHints.ContainsKey(reference))
                {
                    if (files.archiveHints.Count == 1024) files.archiveHints.Clear();
                    files.archiveHints[reference] = (result, result.Path[..end]);
                }
            }
            return results[reference] = result;
        }
    }
    public ReadBatch BeginReadBatch() => new(this);

    /// <summary>Null means the mount has no reliable revision: read afresh.</summary>
    public GameFileVersion? VersionOf(ResolvedGameFile file)
    {
        if (file.ArchiveEntry is not null) return new(mountId, file.Layer, file.Path, 0);
        if (file.PhysicalPath is { } path)
        {
            var info = new FileInfo(path);
            return info.Exists ? new(mountId, file.Layer, path, info.LastWriteTimeUtc.Ticks, info.Length) : null;
        }
        return file.Layer == GameFileLayer.Translation ? new(mountId, file.Layer, file.Path, TranslationRevision) : null;
    }
}
