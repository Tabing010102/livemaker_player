namespace LiveMaker.Core.Vm;

public sealed record ScriptLocation(string Script, int Instruction, uint Line)
{
    public override string ToString() => $"{Script}:{Line} [pc={Instruction}]";
}
public sealed record VmTraceEntry(long TimeMs, string Kind, string Detail, ScriptLocation? Location = null,
    string? Sender = null, int? Page = null);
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
    public event Action<VmTraceEntry>? Trace;
    internal void Emit(VmTraceEntry entry) => Trace?.Invoke(entry);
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
    public uint RandomSeed { get; init; } = 0x4c4d3301;
    public bool TraceInstructions { get; init; }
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
    internal void ClearEdges() { LeftClick = false; RightClick = false; KeysClicked.Clear(); KeysRepeated.Clear(); }
}
