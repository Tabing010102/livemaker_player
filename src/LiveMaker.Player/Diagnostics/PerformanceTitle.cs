using System.Diagnostics;
using System.Globalization;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Diagnostics;
using Raylib_cs;

namespace LiveMaker.Player.Diagnostics;

public enum PerformancePage { Off, Frames, Vm, Runtime }

internal readonly record struct VmTitleState(string? GameTitle, long Instructions, VmState State, ScriptLocation? Location);

internal readonly record struct RuntimeTotals(long HeapBytes, long AllocatedBytes, int Gen0, int Gen1, int Gen2,
    long WorkingSetBytes, int Threads, TimeSpan CpuTime)
{
    public static RuntimeTotals Read()
    {
        using var process = Process.GetCurrentProcess();
        return new(GC.GetGCMemoryInfo().HeapSizeBytes, GC.GetTotalAllocatedBytes(precise: false),
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2),
            process.WorkingSet64, process.Threads.Count, process.TotalProcessorTime);
    }
}

/// <summary>Nearest-rank P99 across the last 600 complete inter-present intervals (~10 seconds at 60 FPS).</summary>
internal sealed class FrameHistory
{
    private readonly long[] ring = new long[600], sorted = new long[600];
    private int next, count;
    public void Clear() => next = count = 0;
    public void Add(long duration)
    {
        ring[next] = duration;
        if (++next == ring.Length) next = 0;
        if (count < ring.Length) count++;
    }
    public double? LowFps(long frequency)
    {
        if (count < 100) return null;
        Array.Copy(ring, sorted, count);
        Array.Sort(sorted, 0, count);
        long p99 = sorted[count - count / 100 - 1]; // ceil(.99 * count) - 1
        return p99 > 0 ? (double)frequency / p99 : null;
    }
}

/// <summary>Game-thread sampler. Inter-present intervals include frame pacing, and paused VMs contribute no ticks.</summary>
internal sealed class PerformanceTitle
{
    private readonly record struct Sample(double Fps, double? Low, double? AverageMs, double? MaxMs, double Tps, double Ips,
        double AllocMiBPerSecond, int Gen0, int Gen1, int Gen2, double CpuPercent);

    private const int Key = (int)KeyboardKey.F4;
    private const double MiB = 1024 * 1024;
    private readonly WindowCaption caption;
    private readonly TimeProvider clock;
    private readonly Func<VmTitleState> readVm;
    private readonly Func<RuntimeTotals> readTotals;
    private readonly Func<FontStorageStatistics>? fontStorage;
    private FrameHistory? history;
    public PerformancePage Page { get; private set; }
    private float scale = 1;
    private int targetFps = 60;
    private bool vsync;
    private double speed = 1;
    private bool speedMax;
    private double? actualSpeed;
    private bool stationary;
    private Sample? sample;
    private bool swallowKey;
    private long start, startInstructions, totalFrameTime, maxFrameTime;
    private long? lastPresent;
    private int frames, intervals, updates;
    private RuntimeTotals baseline;

    private PerformanceTitle(WindowCaption caption, Func<VmTitleState> readVm, TimeProvider clock, Func<RuntimeTotals> readTotals, Func<FontStorageStatistics>? fontStorage)
    { this.caption = caption; this.readVm = readVm; this.clock = clock; this.readTotals = readTotals; this.fontStorage = fontStorage; }

    public static PerformanceTitle? Create(GameOptions options, WindowCaption caption, Func<VmTitleState> readVm,
        TimeProvider? clock = null, Func<RuntimeTotals>? readTotals = null, Func<FontStorageStatistics>? fontStorage = null)
    {
        if (!options.AllowsDeveloperWindows) return null;
        var title = new PerformanceTitle(caption, readVm, clock ?? TimeProvider.System, readTotals ?? RuntimeTotals.Read, fontStorage);
        if (options.PerfTitle != PerformancePage.Off) title.Show(options.PerfTitle);
        return title;
    }

    public void SetTiming(int fps, bool sync, double rate)
    {
        targetFps = fps; vsync = sync; speedMax = double.IsPositiveInfinity(rate); speed = speedMax ? 1 : rate;
        var vm = readVm();
        caption.Set(vm.GameTitle, Page == PerformancePage.Vm ? FormatPage(vm) : caption.Summary, scale, speed, actualSpeed, stationary, speedMax);
    }

    public void SetActualSpeed(double? actual, bool isStationary)
    {
        actualSpeed = actual; stationary = isStationary;
        var vm = readVm(); caption.Set(vm.GameTitle, Page == PerformancePage.Vm ? FormatPage(vm) : caption.Summary, scale, speed, actualSpeed, stationary, speedMax);
    }

    public void NextPage() => Show(Page == PerformancePage.Runtime ? PerformancePage.Off : Page + 1);

    internal void ResetSession()
    {
        actualSpeed = null; stationary = false;
        history?.Clear(); lastPresent = null; sample = null;
        var vm = readVm();
        if (Page != PerformancePage.Off) StartInterval(clock.GetTimestamp(), vm.Instructions, readTotals());
        caption.Set(vm.GameTitle, FormatPage(vm), scale, speed, isMax: speedMax);
    }

    public void Show(PerformancePage next)
    {
        if (next == Page) return;
        var vm = readVm();
        if (Page == PerformancePage.Off)
        {
            history ??= new(); history.Clear(); lastPresent = null; sample = null;
            StartInterval(clock.GetTimestamp(), vm.Instructions, readTotals());
        }
        Page = next;
        caption.Set(vm.GameTitle, FormatPage(vm), scale, speed, actualSpeed, stationary, speedMax);
    }

    public PlayerInput FilterInput(PlayerInput input)
    {
        if (!swallowKey)
        {
            // Only plain F4. In particular Alt+F4 remains the platform's close-window gesture.
            if (!input.PressedKeys.Contains(Key) || input.DownKeys.Any(Modifier) || input.ReleasedKeys.Any(Modifier)) return input;
            NextPage();
        }
        swallowKey = !input.ReleasedKeys.Contains(Key) && (input.DownKeys.Contains(Key) || input.PressedKeys.Contains(Key));
        return input with { PressedKeys = WithoutKey(input.PressedKeys), DownKeys = WithoutKey(input.DownKeys), ReleasedKeys = WithoutKey(input.ReleasedKeys) };

        static bool Modifier(int k) => k is >= (int)KeyboardKey.LeftShift and <= (int)KeyboardKey.RightSuper;
        static IReadOnlyList<int> WithoutKey(IReadOnlyList<int> keys) => !keys.Contains(Key) ? keys :
            keys.Count == 1 ? [] : keys.Where(k => k != Key).ToArray();
    }

    public void VmUpdated() { if (Page != PerformancePage.Off) updates++; }

    public void Presented(string? gameTitle, float viewportScale = 1)
    {
        scale = viewportScale;
        string? summary = caption.Summary;
        if (summary is not null)
        {
            long now = clock.GetTimestamp();
            frames++;
            if (lastPresent is { } previous)
            {
                long duration = now - previous;
                totalFrameTime += duration; maxFrameTime = Math.Max(maxFrameTime, duration); intervals++;
                history!.Add(duration);
            }
            lastPresent = now;
            if (now - start >= clock.TimestampFrequency)
            {
                var vm = readVm(); var totals = readTotals();
                double seconds = (double)(now - start) / clock.TimestampFrequency;
                double msPerTick = 1000.0 / clock.TimestampFrequency;
                sample = new(frames / seconds, history!.LowFps(clock.TimestampFrequency),
                    intervals == 0 ? null : totalFrameTime * msPerTick / intervals, intervals == 0 ? null : maxFrameTime * msPerTick,
                    updates / seconds, (vm.Instructions - startInstructions) / seconds, (totals.AllocatedBytes - baseline.AllocatedBytes) / MiB / seconds,
                    totals.Gen0 - baseline.Gen0, totals.Gen1 - baseline.Gen1, totals.Gen2 - baseline.Gen2,
                    (totals.CpuTime - baseline.CpuTime).TotalSeconds * 100 / seconds);
                StartInterval(now, vm.Instructions, totals);
                summary = FormatPage(vm);
            }
        }
        caption.Set(gameTitle, summary, scale, speed, actualSpeed, stationary, speedMax);
    }

    private string? FormatPage(VmTitleState vm)
    {
        static string N(double? value, string format) => value?.ToString(format, CultureInfo.InvariantCulture) ?? "-";
        switch (Page)
        {
            case PerformancePage.Frames:
                return $"[1/3] FPS {N(sample?.Fps, "0.#")} | 1% low {N(sample?.Low, "0.#")} FPS | avg/max {N(sample?.AverageMs, "F1")}/{N(sample?.MaxMs, "F1")}ms";
            case PerformancePage.Vm:
                string location = "-";
                if (vm.Location is { } loc)
                {
                    var leaf = loc.Script.AsSpan(loc.Script.AsSpan().LastIndexOfAny('\\', '/') + 1);
                    location = string.Create(CultureInfo.InvariantCulture, $"{leaf} pc{loc.Instruction}");
                }
                string cap = targetFps == 0 ? "unlimited" : targetFps.ToString(CultureInfo.InvariantCulture);
                string speedLabel = WindowCaption.SpeedLabel(speed, speedMax, actualSpeed, stationary);
                return string.Create(CultureInfo.InvariantCulture, $"[2/3] VM {N(sample?.Tps, "0.#")} TPS | {N(sample?.Ips, "F0")} i/s | {vm.State} {location} | cap {cap}, VSync {(vsync ? "on" : "off")}, speed {speedLabel}");
            case PerformancePage.Runtime:
                string gc = sample is { } s ? string.Create(CultureInfo.InvariantCulture, $"{s.Gen0}/{s.Gen1}/{s.Gen2}") : "-/-/-";
                string fonts = fontStorage?.Invoke() is { } f ? string.Create(CultureInfo.InvariantCulture,
                    $" | Font map {f.MappedBytes / MiB:F1}MiB (WS {N(f.ResidentMappedBytes / MiB, "F1")}) managed {f.ManagedBytes / MiB:F1}MiB") : "";
                return string.Create(CultureInfo.InvariantCulture,
                    $"[3/3] Heap {baseline.HeapBytes / MiB:F0}MiB Alloc {N(sample?.AllocMiBPerSecond, "F1")}MiB/s GC {gc} | WS {baseline.WorkingSetBytes / MiB:F0}MiB T{baseline.Threads} CPU {N(sample?.CpuPercent, "F0")}%{fonts}");
            default: return null;
        }
    }

    private void StartInterval(long now, long instructions, RuntimeTotals totals)
    {
        start = now; startInstructions = instructions; baseline = totals;
        frames = intervals = updates = 0; totalFrameTime = maxFrameTime = 0;
    }
}
