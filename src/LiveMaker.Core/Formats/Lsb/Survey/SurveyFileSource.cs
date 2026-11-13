using LiveMaker.Core.Archive;

namespace LiveMaker.Core.Formats.Lsb.Survey;

public sealed record SurveyFile(string Name, long? UncompressedSize, string? StorageMethod = null);
public sealed record SurveyArchiveInfo(uint Version, int ScrambledEntries, long StoredBytes)
{
    public int Entries { get; init; }
    public long ArchiveOffset { get; init; }
    public long DirectoryBytes { get; init; }
    public long PayloadBytes { get; init; }
    public required string SourceKind { get; init; }
    public Dictionary<string, long> EncryptionFlags { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>Minimal read-only file source, independent of directory or archive layout.</summary>
public interface ISurveyFileSource
{
    IReadOnlyList<SurveyFile> Files { get; }
    SurveyArchiveInfo? ArchiveInfo { get; }
    Stream OpenRead(string name);

    /// <summary>Looks up a resource reference; mounted game sources apply VFS overrides here.</summary>
    Stream? TryOpenResource(string reference)
    {
        var normalized = GamePath.Normalize(reference);
        var file = Files.FirstOrDefault(f => GamePath.Normalize(f.Name).Equals(normalized, StringComparison.OrdinalIgnoreCase));
        return file is null ? null : OpenRead(file.Name);
    }
}

public sealed class DirectorySurveyFileSource : ISurveyFileSource
{
    private readonly Dictionary<string, string> paths = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<SurveyFile> Files { get; }
    public SurveyArchiveInfo? ArchiveInfo => null;

    public DirectorySurveyFileSource(string directory)
    {
        var root = Path.GetFullPath(directory);
        var files = new List<SurveyFile>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = GamePath.Normalize(Path.GetRelativePath(root, path)).Replace('\\', '/');
            paths.Add(name, path);
            files.Add(new(name, new FileInfo(path).Length));
        }
        Files = files;
    }

    public Stream OpenRead(string name) => File.OpenRead(paths[GamePath.Normalize(name).Replace('\\', '/')]);
}
