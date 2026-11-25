using System.Globalization;
using LiveMaker.Core.Host;
using LiveMaker.Media.Diagnostics;

namespace LiveMaker.Player.Diagnostics;

internal readonly record struct RecordingPoint(long Time, long Instructions, int Pages, string? Location);

/// <summary>One bounded interactive recording, independent of both F4 and the launch-time JSONL.
/// FPS uses completed presents / wall time; p95 is over all complete inter-present intervals.</summary>
internal sealed class PerformanceRecording(string directory, Func<string> title, Func<RecordingPoint> point,
    Func<Dictionary<string, CacheStatistics>> caches, TimeProvider clock) : IDisposable
{
    private PerformanceLog? writer;
    private PerformanceRecord? baseline;
    private List<double>? intervals;
    private double deadline, previousPresent;
    private long peak;
    private int frames;
    private string path = "";
    internal int? Remaining => writer is null ? null : Math.Max(0, (int)Math.Ceiling((deadline - writer.ElapsedMs) / 1000));
    internal static string DirectoryForLog(string? file) => Path.Combine(file is null ? Path.Combine(PlayerDataPaths.Root, "logs") : Path.GetDirectoryName(Path.GetFullPath(file))!, "perf");

    internal string Start(int seconds, ConsoleLocale ui)
    {
        if (Remaining is int left) return ui.Format(UiText.PsAlreadyRecording, left);
        string safe = string.Concat(title().Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) ? '_' : c));
        // Leave room for the rest of the filename in a single Windows filesystem component.
        if (safe.Length > 200) safe = safe[..(char.IsHighSurrogate(safe[199]) ? 199 : 200)];
        string stem = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"perf-{safe}-{clock.GetLocalNow():yyyyMMdd-HHmmss}"));
        for (int n = 1; ; n++)
        {
            path = stem + (n == 1 ? "" : "-" + n.ToString(CultureInfo.InvariantCulture)) + ".jsonl";
            try { writer = new(path, 1000, clock, FileMode.CreateNew); break; }
            catch (IOException) when (File.Exists(path)) { } // Never truncate a recording stopped and restarted within one second.
        }
        try { baseline = Sample("start"); }
        catch { Dispose(); throw; }
        peak = baseline.WorkingSetBytes; frames = 0; intervals = []; deadline = baseline.ElapsedMs + seconds * 1000;
        return ui.Format(UiText.PsRecordingStarted, path);
    }
    internal void Presented()
    {
        if (writer is null) return;
        double now = writer.ElapsedMs;
        if (frames++ != 0) { double ms = now - previousPresent; intervals!.Add(ms); writer.PresentInterval(ms); }
        previousPresent = now;
    }
    internal void Update(ConsoleLocale ui, PlayerLog log, bool finish = false)
    {
        if (writer is null) return;
        try
        {
            if (finish || writer.ElapsedMs >= deadline) log.Write(LogLevel.Info, LogSource.Console, Stop(ui));
            else if (writer.SampleDue) peak = Math.Max(peak, Sample("sample").WorkingSetBytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Dispose(); log.Write(LogLevel.Warn, LogSource.Console, ui.Format(UiText.Failure, e.Message)); }
    }
    internal string Stop(ConsoleLocale ui)
    {
        if (writer is null) throw new FormatException(ui[UiText.PsNotRecording]);
        try
        {
            var end = Sample("final"); var start = baseline!;
            double s = (end.ElapsedMs - start.ElapsedMs) / 1000;
            intervals!.Sort(); // Use the recording's buffer in place; release it on stop.
            return ui.Format(UiText.PsSummary, s <= 0 ? 0 : frames / s, PerformanceLog.Percentile(intervals, .95),
                s <= 0 ? 0 : (end.AllocatedBytes - start.AllocatedBytes) / (CacheBudgets.MiB * s),
                end.Collections[0] - start.Collections[0], end.Collections[1] - start.Collections[1], end.Collections[2] - start.Collections[2],
                Math.Max(peak, end.WorkingSetBytes) / (double)CacheBudgets.MiB, path);
        }
        finally { Dispose(); }
    }
    private PerformanceRecord Sample(string kind)
    {
        var p = point(); return writer!.WriteSample(kind, p.Time, p.Instructions, p.Pages, p.Location, caches, aligned: true);
    }
    public void Dispose() { var closed = writer; writer = null; baseline = null; intervals = null; closed?.Dispose(); }
}
