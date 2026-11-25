using LiveMaker.Core.Expressions;

namespace LiveMaker.Player.Diagnostics;

internal sealed partial class VariableInspector
{
    private sealed record Sample(long Identity, int[] Shape, LmValue[] Values);
    private Dictionary<string, Sample> samples = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> recent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> observed = new(StringComparer.OrdinalIgnoreCase);
    private bool recentLimited;
    private int recentRevision;
    private int structureRevision;
    private Dictionary<string, (string Type, int[] Shape)> rootSchema = new(StringComparer.OrdinalIgnoreCase);
    private long nextSample;
    private bool tracking;

    internal void HideBrowser() { tracking = false; samples.Clear(); nextSample = 0; }

    private void Observe(string address, string value)
    {
        if (!observed.TryGetValue(address, out var options)) observed.Add(address, options = []);
        if (options.Count > 0 && options[0] == value) return;
        options.Remove(value); options.Insert(0, value);
        if (options.Count > 12) options.RemoveAt(12);
    }

    private void SampleChanges(long now)
    {
        tracking = true;
        if (now < nextSample) return;
        nextSample = now + 350; recentLimited = false;
        foreach (string expired in recent.Where(p => now - p.Value >= 30_000).Select(p => p.Key).ToArray()) { recent.Remove(expired); recentRevision++; }
        int remaining = ElementBudget;
        var next = new Dictionary<string, Sample>(StringComparer.OrdinalIgnoreCase);
        var schema = new Dictionary<string, (string Type, int[] Shape)>(StringComparer.OrdinalIgnoreCase); bool structuralChange = false;
        foreach (var root in Roots())
        {
            var shape = Shape(root); string type = root.Table is not null ? "Table" : root.Ref!.Value.Type.ToString();
            schema[root.Address] = (type, shape);
            structuralChange |= !rootSchema.TryGetValue(root.Address, out var old) || old.Type != type || !old.Shape.AsSpan().SequenceEqual(shape);
            bool container = root.IsArray || root.Table is not null;
            int count = container ? Elements(root) : 1;
            if (container && count > remaining) { recentLimited = true; continue; }
            if (container) remaining -= count;
            long identity = Id((object?)root.Table ?? root.Ref?.Variable ?? (object)vm);
            bool baseline = !samples.TryGetValue(root.Address, out var sample) || sample.Identity != identity || !shape.AsSpan().SequenceEqual(sample.Shape);
            if (baseline) sample = new(identity, shape, new LmValue[count]);
            for (int i = 0; i < count; i++)
            {
                var value = ReadValue(root, container ? i : -1);
                if (!baseline && sample!.Values[i] != value)
                {
                    string address = container ? root.Address + Subscript(root, i) : root.Address;
                    Observe(address, Raw(sample.Values[i])); Observe(address, Raw(value));
                    recent[address] = now; recentRevision++;
                }
                sample!.Values[i] = value;
            }
            next[root.Address] = sample!;
        }
        samples = next;
        if (structuralChange || schema.Count != rootSchema.Count) structureRevision++;
        rootSchema = schema;
    }
}
