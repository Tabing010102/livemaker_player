using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public enum VariableScope : byte { Global, AutoDestroy, Local, Status }
public sealed record VariableEntry(string Name, LmVariable Variable, VariableScope Scope, int OwnerDepth);

public sealed partial class VariableStore
{
    private readonly List<VariableEntry> entries = [];
    private readonly Dictionary<string, VariableEntry> shared = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Dictionary<string, VariableEntry>> locals = [];
    private readonly Dictionary<LmVariable, ValueReference> references = [];
    public int Depth { get; set; }
    public IReadOnlyList<VariableEntry> Entries => entries;
    public VariableEntry? Find(string name) => locals.GetValueOrDefault(Depth)?.GetValueOrDefault(name) ?? shared.GetValueOrDefault(name);
    public ValueReference? Resolve(string name) => Find(name) is { } entry ? references[entry.Variable] : null;
    public LmVariable Declare(string name, OperandType type, VariableScope scope, Func<LmValue> initialize)
    {
        var entry = scope == VariableScope.Local ? locals.GetValueOrDefault(Depth)?.GetValueOrDefault(name) : shared.GetValueOrDefault(name);
        if (entry is null)
        {
            entry = new(name, new(type), scope, scope is VariableScope.Local or VariableScope.AutoDestroy ? Depth : -1);
            entries.Add(entry);
            Index(entry);
        }
        else if (entry.Scope == VariableScope.Status) return entry.Variable;
        entry.Variable.SetScalar(initialize());
        return entry.Variable;
    }
    public bool Delete(string name)
    {
        if (Find(name) is not { } entry || !entries.Remove(entry)) return false;
        Unindex(entry); return true;
    }
    public void ReturnFrom(int depth)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
            if (entries[i].OwnerDepth == depth) { var entry = entries[i]; entries.RemoveAt(i); Unindex(entry); }
    }
    public void RemoveFrameDepth(int depth)
    {
        ReturnFrom(depth);
        for (var i = 0; i < entries.Count; i++)
            if (entries[i].OwnerDepth > depth) entries[i] = entries[i] with { OwnerDepth = entries[i].OwnerDepth - 1 };
        Reindex();
    }
    public void Clear(bool keepStatus = true) { entries.RemoveAll(e => !keepStatus || e.Scope != VariableScope.Status); Reindex(); }
    internal void Restore(IEnumerable<VariableEntry> restored, bool status)
    {
        entries.RemoveAll(e => (e.Scope == VariableScope.Status) == status);
        entries.AddRange(restored);
        Reindex();
    }
    internal void RestoreSessionOrder(int[] order) { SessionOrder.Restore(entries, v => v.Scope == VariableScope.Status, order); Reindex(); }
    private void Index(VariableEntry entry)
    {
        if (entry.Scope == VariableScope.Local)
        {
            if (!locals.TryGetValue(entry.OwnerDepth, out var scope)) locals[entry.OwnerDepth] = scope = new(StringComparer.OrdinalIgnoreCase);
            scope[entry.Name] = entry;
        }
        else shared[entry.Name] = entry;
        references[entry.Variable] = ValueReference.For(entry.Variable);
    }
    private void Reindex()
    {
        shared.Clear(); locals.Clear(); references.Clear();
        foreach (var entry in entries) Index(entry);
    }
    private void Unindex(VariableEntry entry)
    {
        var index = entry.Scope == VariableScope.Local ? locals[entry.OwnerDepth] : shared;
        index.Remove(entry.Name); references.Remove(entry.Variable);
        // Native restores may contain older entries shadowed by the removed declaration.
        var previous = entries.LastOrDefault(e => e.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase) &&
            (entry.Scope == VariableScope.Local ? e.Scope == VariableScope.Local && e.OwnerDepth == entry.OwnerDepth : e.Scope != VariableScope.Local));
        if (previous is not null) index[previous.Name] = previous;
    }
}
