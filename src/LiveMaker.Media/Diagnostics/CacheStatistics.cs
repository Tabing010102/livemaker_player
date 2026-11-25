namespace LiveMaker.Media.Diagnostics;

/// <summary>Payload bytes, not allocator/driver overhead. Counters are cumulative for the session.</summary>
public sealed record CacheStatistics(int Entries, long Bytes, long Hits, long Misses, long Evictions,
    long BudgetBytes = long.MaxValue, long PinnedBytes = 0)
{
    public long UnderrunFrames { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FontStorageStatistics? FontStorage { get; init; }
}

/// <summary>Mapped address space and the subset currently resident (whole OS pages; null when
/// unavailable). Managed payload counts catalog memory assets and LFT, independently of the maps.</summary>
public sealed record FontStorageStatistics(int MappedFiles, long MappedBytes, long? ResidentMappedBytes, long ManagedBytes);

public sealed record MediaOperation(string Kind, string Source, double Milliseconds);
