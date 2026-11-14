using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Media.Diagnostics;

namespace LiveMaker.Player.Diagnostics;

public sealed record FrameDistribution(int Count, double AverageMs, double P95Ms, double P99Ms, double MaxMs, int Stalls);
public sealed record PerformanceRecord(string Kind, double ElapsedMs)
{
    public long TimeMs { get; init; }
    public long Instructions { get; init; }
    public long WorkingSetBytes { get; init; }
    public long PrivateBytes { get; init; }
    public long ManagedBytes { get; init; }
    public long HeapBytes { get; init; }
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
    private readonly Process process = Process.GetCurrentProcess();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly List<double> frames = [];
    private readonly List<MediaOperation> operations = [];
    private readonly int intervalMs;
    private long nextSample;
    public PerformanceLog(string path, int intervalMs = 5000)
    {
        this.intervalMs = intervalMs; nextSample = intervalMs;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        writer = new(path, false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
    }
    public void Operation(MediaOperation value) => operations.Add(value);
    public void Startup(string stage, double milliseconds)
    {
        Write(new("startup", clock.Elapsed.TotalMilliseconds) { StagesMs = new() { [stage] = milliseconds }, Operations = operations.ToArray() });
        operations.Clear();
    }
    public void Frame(double milliseconds, long now, Dictionary<string, double> stages)
    {
        frames.Add(milliseconds);
        if (milliseconds > 50) Write(new("stall", clock.Elapsed.TotalMilliseconds)
            { TimeMs = now, FrameMs = milliseconds, StagesMs = stages, Operations = operations.ToArray() });
        operations.Clear();
    }
    public void Sample(long now, long instructions, int pages, string? location, Func<Dictionary<string, CacheStatistics>> caches, bool final = false)
    {
        if (!final && clock.ElapsedMilliseconds < nextSample) return;
        nextSample = clock.ElapsedMilliseconds + intervalMs;
        process.Refresh();
        var memory = GC.GetGCMemoryInfo();
        Write(new(final ? "final" : "sample", clock.Elapsed.TotalMilliseconds)
        {
            TimeMs = now, Instructions = instructions, Pages = pages, Location = location,
            WorkingSetBytes = process.WorkingSet64, PrivateBytes = process.PrivateMemorySize64,
            ManagedBytes = GC.GetTotalMemory(false), HeapBytes = memory.HeapSizeBytes,
            AllocatedBytes = GC.GetTotalAllocatedBytes(false), Collections = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)],
            GcPauseMs = GC.GetTotalPauseDuration().TotalMilliseconds, Frames = Distribution(frames), Caches = caches()
        });
        frames.Clear();
    }
    public static FrameDistribution Distribution(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return new(0, 0, 0, 0, 0, 0);
        double Percentile(double p) => sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * p) - 1, 0, sorted.Length - 1)];
        return new(sorted.Length, sorted.Average(), Percentile(.95), Percentile(.99), sorted[^1], sorted.Count(v => v > 50));
    }
    private void Write(PerformanceRecord value) => writer.WriteLine(JsonSerializer.Serialize(value, PerformanceJsonContext.Default.PerformanceRecord));
    public void Dispose() { writer.Dispose(); process.Dispose(); }
}
