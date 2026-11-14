using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Archive;

internal sealed class ArchiveTemporaryDirectory : IDisposable
{
    public ArchiveTemporaryDirectory()
    {
        Path = TestArtifacts.DirectoryFor("archive-tests/" + Guid.NewGuid().ToString("N"));
    }

    public string Path { get; }
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
