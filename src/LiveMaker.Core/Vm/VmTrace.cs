namespace LiveMaker.Core.Vm;

public sealed record ScriptLocation(string Script, int Instruction, uint Line)
{
    public override string ToString() => $"{Script}:{Line} [pc={Instruction}]";
}
public sealed record VmTraceEntry(long TimeMs, string Kind, string Detail, ScriptLocation? Location = null,
    string? Sender = null, int? Page = null)
{
    public string? Source { get; init; }
}
public sealed record ResourceNotice(string Kind, string Source, long TimeMs, ScriptLocation? Location);
public sealed record VmFrameStatus(string Script, int NextInstruction, string? WaitKind, string? WaitTarget, long? Deadline, bool Event,
    string? WaitExpression, string[] Parameters);
public sealed class UnimplementedItem(string kind, string name, ScriptLocation? firstLocation)
{
    public string Kind { get; } = kind;
    public string Name { get; } = name;
    public long Count { get; internal set; }
    public ScriptLocation? FirstLocation { get; } = firstLocation;
}
public sealed class VmDiagnostics
{
    private readonly Dictionary<(string Kind, string Name), UnimplementedItem> unimplemented = [];
    public IReadOnlyCollection<UnimplementedItem> Unimplemented => unimplemented.Values;
    public List<VmTraceEntry> Errors { get; } = [];
    public List<VmTraceEntry> Warnings { get; } = [];
    public List<ResourceNotice> ResourceNotices { get; } = [];
    public event Action<VmTraceEntry>? Trace;
    internal void Emit(VmTraceEntry entry) => Trace?.Invoke(entry);
    internal void Warn(long now, string detail, ScriptLocation? location = null, string? source = null)
    {
        var entry = new VmTraceEntry(now, "warning", detail, location) { Source = source };
        Warnings.Add(entry); Emit(entry);
    }
    internal void Missing(long now, string kind, string name, ScriptLocation? location)
    {
        var key = (kind, name);
        if (!unimplemented.TryGetValue(key, out var item))
        {
            item = new(kind, name, location); unimplemented.Add(key, item);
            Emit(new(now, "unimpl:" + kind, name, location));
        }
        item.Count++;
    }
}
public enum VmState { Ready, Running, Waiting, Completed, Faulted, Terminated }
public sealed class VmOptions
{
    public int InstructionsPerUpdate { get; init; } = 10000;
    public int MaximumStackDepth { get; init; } = 256;
    public bool InstantText { get; init; }
    public DateTime CalendarEpoch { get; init; } = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    /// <summary>Interactive calendar, independent of playback speed and pauses. Null uses CalendarEpoch + VM time.</summary>
    public TimeProvider? CalendarClock { get; init; }
    public uint RandomSeed { get; init; } = 0x4c4d3301;
    /// <summary>May also be toggled by the host on the VM thread between updates.</summary>
    public bool TraceInstructions { get; set; }
    public bool CollectCoverage { get; init; }
}

public sealed class VmInput
{
    public int MouseX { get; set; }
    public int MouseY { get; set; }
    public bool LeftDown { get; set; }
    public bool RightDown { get; set; }
    public bool LeftClick { get; set; }
    public bool RightClick { get; set; }
    public HashSet<int> KeysDown { get; } = [];
    public HashSet<int> KeysClicked { get; } = [];
    public HashSet<int> KeysRepeated { get; } = [];
    public HashSet<int> KeysReleased { get; } = [];
    public int RepeatDelayMs { get; set; } = 400;
    public int RepeatIntervalMs { get; set; } = 50;
    private readonly Dictionary<int, long> nextRepeat = [];
    internal void UpdateRepeat(long now)
    {
        foreach (var key in nextRepeat.Keys.Where(k => !KeysDown.Contains(k)).ToArray()) { KeysReleased.Add(key); nextRepeat.Remove(key); }
        foreach (var key in KeysClicked) KeysRepeated.Add(key);
        foreach (var key in KeysDown)
        {
            if (!nextRepeat.TryGetValue(key, out long next) || KeysClicked.Contains(key))
            { KeysClicked.Add(key); KeysRepeated.Add(key); nextRepeat[key] = now + Math.Max(1, RepeatDelayMs); }
            else if (now >= next) { KeysRepeated.Add(key); nextRepeat[key] = now + Math.Max(1, RepeatIntervalMs); }
        }
    }
    internal void ClearEdges() { LeftClick = false; RightClick = false; KeysClicked.Clear(); KeysRepeated.Clear(); KeysReleased.Clear(); }
    /// <summary>Clears device state and repeat timers when a host overlay takes input ownership.</summary>
    public void Reset() { ClearEdges(); KeysDown.Clear(); nextRepeat.Clear(); LeftDown = false; RightDown = false; }
}
