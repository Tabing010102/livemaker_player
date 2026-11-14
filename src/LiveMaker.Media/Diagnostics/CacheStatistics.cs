namespace LiveMaker.Media.Diagnostics;

/// <summary>Payload bytes, not allocator/driver overhead. Counters are cumulative for the session.</summary>
public sealed record CacheStatistics(int Entries, long Bytes, long Hits, long Misses, long Evictions,
    long BudgetBytes = long.MaxValue, long PinnedBytes = 0)
{
    public long UnderrunFrames { get; init; }
}

public sealed record MediaOperation(string Kind, string Source, double Milliseconds);
