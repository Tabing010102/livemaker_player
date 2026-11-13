using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public enum VariableScope : byte { Global, AutoDestroy, Local, Status }
public sealed record VariableEntry(string Name, LmVariable Variable, VariableScope Scope, int OwnerDepth);

public sealed class VariableStore
{
    private readonly List<VariableEntry> entries = [];
    public int Depth { get; set; }
    public IReadOnlyList<VariableEntry> Entries => entries;
    public VariableEntry? Find(string name) => entries.LastOrDefault(e => e.Scope == VariableScope.Local && e.OwnerDepth == Depth && Same(e.Name, name))
        ?? entries.LastOrDefault(e => e.Scope != VariableScope.Local && Same(e.Name, name));
    public ValueReference? Resolve(string name) => Find(name) is { } entry ? ValueReference.For(entry.Variable) : null;
    public LmVariable Declare(string name, OperandType type, VariableScope scope, Func<LmValue> initialize)
    {
        var entry = entries.LastOrDefault(e => Same(e.Name, name) && (scope == VariableScope.Local
            ? e.Scope == VariableScope.Local && e.OwnerDepth == Depth : e.Scope != VariableScope.Local));
        if (entry is null)
        {
            entry = new(name, new(type), scope, scope is VariableScope.Local or VariableScope.AutoDestroy ? Depth : -1);
            entries.Add(entry);
        }
        else if (entry.Scope == VariableScope.Status) return entry.Variable;
        entry.Variable.SetScalar(initialize());
        return entry.Variable;
    }
    public bool Delete(string name) => Find(name) is { } entry && entries.Remove(entry);
    public void ReturnFrom(int depth) => entries.RemoveAll(e => e.OwnerDepth == depth);
    public void RemoveFrameDepth(int depth)
    {
        ReturnFrom(depth);
        for (var i = 0; i < entries.Count; i++)
            if (entries[i].OwnerDepth > depth) entries[i] = entries[i] with { OwnerDepth = entries[i].OwnerDepth - 1 };
    }
    public void Clear(bool keepStatus = true) => entries.RemoveAll(e => !keepStatus || e.Scope != VariableScope.Status);
    internal void Restore(IEnumerable<VariableEntry> restored, bool status)
    {
        entries.RemoveAll(e => (e.Scope == VariableScope.Status) == status);
        entries.AddRange(restored);
    }
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
