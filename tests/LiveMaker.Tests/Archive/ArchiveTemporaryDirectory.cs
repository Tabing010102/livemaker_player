namespace LiveMaker.Tests.Archive;

internal sealed class ArchiveTemporaryDirectory : IDisposable
{
    public ArchiveTemporaryDirectory()
    {
        // Keep all generated fixtures inside this worktree's ignored build output.
        Path = System.IO.Path.Combine(AppContext.BaseDirectory, "archive-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
