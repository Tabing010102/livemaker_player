using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Diagnostics;

public sealed record FrameDistribution(int Count, double AverageMs, double P95Ms, double P99Ms, double MaxMs, int Stalls);
public readonly record struct GenerationMemory(long SizeBytes, long FragmentedBytes);
public sealed record PerformanceRecord(string Kind, double ElapsedMs)
{
    public long TimeMs { get; init; }
    public long Instructions { get; init; }
    public long WorkingSetBytes { get; init; }
    public long PrivateBytes { get; init; }
    public long ManagedBytes { get; init; }
    public long HeapBytes { get; init; }
    public long GcCommittedBytes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? GcConserveMemory { get; init; }
    public GenerationMemory[]? Generations { get; init; }
    public long AllocatedBytes { get; init; }
    public int[] Collections { get; init; } = [];
    public double GcPauseMs { get; init; }
    public FrameDistribution? Frames { get; init; }
    public Dictionary<string, CacheStatistics>? Caches { get; init; }
    public Dictionary<string, double>? StagesMs { get; init; }
    public IReadOnlyList<MediaOperation>? Operations { get; init; }
    public double FrameMs { get; init; }
    public int Pages { get; init; }
    public string? Location { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PerformanceRecord))]
internal sealed partial class PerformanceJsonContext : JsonSerializerContext;

/// <summary>Optional render-thread JSONL recorder. Sampling never collects the GC or changes the VM clock.</summary>
public sealed class PerformanceLog : IDisposable
{
    private readonly StreamWriter writer;
    private readonly Process process;
    private readonly TimeProvider clock;
    private readonly long started;
    internal double ElapsedMs => clock.GetElapsedTime(started).TotalMilliseconds;
    private readonly List<double> frames = [];
    private readonly List<MediaOperation> operations = [];
    private readonly int intervalMs;
    private long nextSample;
    public PerformanceLog(string path, int intervalMs = 5000) : this(path, intervalMs, TimeProvider.System, FileMode.Create) { }
    internal PerformanceLog(string path, int intervalMs, TimeProvider clock, FileMode mode)
    {
        this.clock = clock; started = clock.GetTimestamp(); this.intervalMs = intervalMs; nextSample = intervalMs;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        writer = new(new FileStream(path, mode, FileAccess.Write, FileShare.Read), new System.Text.UTF8Encoding(false)) { AutoFlush = true };
        process = Process.GetCurrentProcess();
    }
    public void Operation(MediaOperation value) => operations.Add(value);
    public void Startup(string stage, double milliseconds)
    {
        Write(new("startup", ElapsedMs) { StagesMs = new() { [stage] = milliseconds }, Operations = operations.ToArray() });
        operations.Clear();
    }
    public void Frame(double milliseconds, long now, Dictionary<string, double> stages)
    {
        frames.Add(milliseconds);
        if (milliseconds > 50) Write(new("stall", ElapsedMs)
            { TimeMs = now, FrameMs = milliseconds, StagesMs = stages, Operations = operations.ToArray() });
        operations.Clear();
    }
    internal void PresentInterval(double milliseconds) => frames.Add(milliseconds);
    internal bool SampleDue => ElapsedMs >= nextSample;
    public void Sample(long now, long instructions, int pages, string? location, Func<Dictionary<string, CacheStatistics>> caches, bool final = false)
    {
        if (final || SampleDue) WriteSample(final ? "final" : "sample", now, instructions, pages, location, caches, aligned: false);
    }
    internal PerformanceRecord WriteSample(string kind, long now, long instructions, int pages, string? location, Func<Dictionary<string, CacheStatistics>> caches, bool aligned)
    {
        double elapsed = ElapsedMs;
        nextSample = aligned ? ((long)elapsed / intervalMs + 1) * intervalMs : (long)elapsed + intervalMs;
        process.Refresh();
        var memory = GC.GetGCMemoryInfo();
        var generations = new GenerationMemory[memory.GenerationInfo.Length];
        for (int i = 0; i < generations.Length; i++)
        {
            var generation = memory.GenerationInfo[i];
            generations[i] = new(generation.SizeAfterBytes, generation.FragmentationAfterBytes);
        }
        var record = new PerformanceRecord(kind, elapsed)
        {
            TimeMs = now, Instructions = instructions, Pages = pages, Location = location,
            WorkingSetBytes = process.WorkingSet64, PrivateBytes = process.PrivateMemorySize64,
            ManagedBytes = GC.GetTotalMemory(false), HeapBytes = memory.HeapSizeBytes,
            GcCommittedBytes = memory.TotalCommittedBytes, GcConserveMemory = MemorySaverLaunch.CurrentLevel, Generations = generations,
            AllocatedBytes = GC.GetTotalAllocatedBytes(false), Collections = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)],
            GcPauseMs = GC.GetTotalPauseDuration().TotalMilliseconds, Frames = Distribution(frames), Caches = caches()
        };
        Write(record); frames.Clear(); return record;
    }
    public static FrameDistribution Distribution(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return new(0, 0, 0, 0, 0, 0);
        return new(sorted.Length, sorted.Average(), Percentile(sorted, .95), Percentile(sorted, .99), sorted[^1], sorted.Count(v => v > 50));
    }
    internal static double Percentile(IReadOnlyList<double> sorted, double p) => sorted.Count == 0 ? 0 : sorted[(int)Math.Ceiling(sorted.Count * p) - 1];
    private void Write(PerformanceRecord value) => writer.WriteLine(JsonSerializer.Serialize(value, PerformanceJsonContext.Default.PerformanceRecord));
    public void Dispose() { try { writer.Dispose(); } finally { process.Dispose(); } }
}
