using System.Globalization;
using System.Text;
using LiveMaker.Core.Archive;

namespace LiveMaker.Core.Formats.Lsb.Survey;

/// <summary>Surveys a VF catalog or an extracted tree; resource references use the mounted VFS.</summary>
public sealed class GameSurveyFileSource : ISurveyFileSource, IDisposable
{
    private readonly GameFileSystem fileSystem;
    private readonly DirectorySurveyFileSource? directorySource;

    private GameSurveyFileSource(GameFileSystem fileSystem)
    {
        this.fileSystem = fileSystem;
        if (fileSystem.Archive is { } archive)
        {
            Files = archive.ActiveEntries.Select(entry => new SurveyFile(GamePath.Normalize(entry.Name).Replace('\\', '/'),
                entry.UncompressedSize, entry.CompressionMethod.ToString())).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
            ArchiveInfo = new(archive.Version, archive.Entries.Count(e => e.IsEncrypted), archive.TotalStoredSize)
            {
                Entries = archive.Entries.Count,
                ArchiveOffset = archive.ArchiveOffset,
                DirectoryBytes = archive.DirectorySize,
                PayloadBytes = archive.Entries.Sum(e => e.PayloadSize),
                SourceKind = archive.SourceKind.ToString(),
                EncryptionFlags = archive.Entries.GroupBy(e => e.EncryptionFlag).ToDictionary(
                    group => group.Key.ToString(CultureInfo.InvariantCulture), group => (long)group.Count(), StringComparer.Ordinal)
            };
        }
        else
        {
            directorySource = new DirectorySurveyFileSource(fileSystem.GameDirectory);
            Files = directorySource.Files;
        }
    }

    public IReadOnlyList<SurveyFile> Files { get; }
    public SurveyArchiveInfo? ArchiveInfo { get; }
    internal IEnumerable<string> ResourcePaths() => fileSystem.EnumerateResourcePaths();

    /// <summary>Accepts EXE/DAT/EXT, a game directory, or a directory containing extracted resources.</summary>
    public static GameSurveyFileSource Open(string path, Encoding encoding)
    {
        var fileSystem = GameFileSystem.Open(path, encoding: encoding);
        try { return new GameSurveyFileSource(fileSystem); }
        catch { fileSystem.Dispose(); throw; }
    }

    public Stream OpenRead(string name) => fileSystem.Archive is { } archive
        ? new MemoryStream(archive.Read(archive.GetEntry(GamePath.Normalize(name))), writable: false)
        : directorySource!.OpenRead(name);

    public Stream? TryOpenResource(string reference) => fileSystem.Exists(reference) ? fileSystem.OpenRead(reference) : null;

    public void Dispose() => fileSystem.Dispose();
}
