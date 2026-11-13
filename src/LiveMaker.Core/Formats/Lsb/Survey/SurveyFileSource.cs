namespace LiveMaker.Core.Formats.Lsb.Survey;

public sealed record SurveyFile(string Name, long? UncompressedSize, string? StorageMethod = null);
public sealed record SurveyArchiveInfo(uint Version, int ScrambledEntries, long StoredBytes);

/// <summary>Minimal read-only file source, independent of directory or archive layout.</summary>
public interface ISurveyFileSource
{
    IReadOnlyList<SurveyFile> Files { get; }
    SurveyArchiveInfo? ArchiveInfo { get; }
    Stream OpenRead(string name);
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
            var name = Path.GetRelativePath(root, path).Replace('\\', '/');
            paths.Add(name, path);
            files.Add(new(name, new FileInfo(path).Length));
        }
        Files = files;
    }

    public Stream OpenRead(string name) => File.OpenRead(paths[name.Replace('\\', '/')]);
}
