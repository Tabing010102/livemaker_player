namespace LiveMaker.Core.Archive;

/// <summary>Takes ownership of an unshared array. A revision always denotes the same bytes, even after an overwrite or restore.</summary>
internal sealed class GameFileData(byte[] bytes)
{
    private static long nextRevision;
    public static GameFileData Empty { get; } = new([]);
    public long Revision { get; } = Interlocked.Increment(ref nextRevision);
    public ReadOnlyMemory<byte> View => bytes;
    // Only used by the detached, internal snapshot encoder; a mem: write replaces the entire instance.
    internal byte[] FrozenBytes => bytes;
    public MemoryStream OpenRead() => new(bytes, writable: false);
}
