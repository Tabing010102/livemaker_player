using LiveMaker.Core.Expressions;

namespace LiveMaker.Player.Diagnostics;

internal sealed record SnapshotInfo(DateTime Time, int Count, bool Limited);

internal sealed partial class VariableInspector
{
    // The address is (root, coordinate tuple), not the VM object or today's flat offset. A whole
    // root needs one address and one packed value array; a narrowed result stores just its hits.
    private sealed class CapturedRoot(int[] shape)
    {
        public readonly int[] Shape = shape;
        public LmValue[] Prefix = [];
        public Dictionary<int, LmValue>? Sparse;
        public LmValue? At(int flat) => (uint)flat < Prefix.Length ? Prefix[flat] :
            Sparse is not null && Sparse.TryGetValue(flat, out var value) ? value : (LmValue?)null;

        public IEnumerable<(int Flat, LmValue Before)> Existing(int[] currentShape)
        {
            bool same = Shape.AsSpan().SequenceEqual(currentShape);
            if (!same && Shape.Length != currentShape.Length) yield break;
            for (int i = 0; i < Prefix.Length; i++)
            {
                int flat = same ? i : RemapFlat(i, Shape, currentShape);
                if (flat >= 0) yield return (flat, Prefix[i]);
            }
            if (Sparse is not null) foreach (var (i, before) in Sparse)
            {
                int flat = same ? i : RemapFlat(i, Shape, currentShape);
                if (flat >= 0) yield return (flat, before);
            }
        }
    }
    private Dictionary<string, CapturedRoot> captured = new(StringComparer.OrdinalIgnoreCase);
    private SnapshotInfo? snapshot;

    private static int RemapFlat(int index, int[] from, int[] to)
    {
        if (from.Length != to.Length) return -1;
        int result = 0, stride = 1;
        for (int i = from.Length - 1; i >= 0; i--)
        {
            int coordinate = index % from[i]; if (coordinate >= to[i]) return -1;
            result += coordinate * stride; stride *= to[i]; index /= from[i];
        }
        return result;
    }

    private LmValue? SnapshotValue(string address, string index)
    {
        if (snapshot is null || !captured.TryGetValue(index.Length == 0 ? address : address[..^index.Length], out var root)) return null;
        if (index.Length == 0) return root.Shape.Length == 0 ? root.At(0) : null;
        return root.At(FlatIndex(index.AsSpan(1, index.Length - 2), root.Shape));
    }

    internal SnapshotInfo RecordSnapshot(BrowserQuery? within = null)
    {
        var next = new Dictionary<string, CapturedRoot>(StringComparer.OrdinalIgnoreCase);
        int count = 0; bool limited = false;
        var roots = Roots().DistinctBy(r => r.Address, StringComparer.OrdinalIgnoreCase);
        if (within is null)
        {
            foreach (var root in roots) { Whole(root); if (limited) break; }
        }
        else
        {
            var parent = within.Parent is null ? null : FindRoot(within.Parent);
            if (parent is not { IsArray: true } and not { Table: not null }) parent = null;
            // Use the displayed result's membership, including offscreen rows, but read *now*.
            // In particular, do not replace the old baseline before resolving a comparison query.
            var p = plan?.Query == within ? plan : BuildPlan(within, parent, Environment.TickCount64);
            if (within.Parent is null)
            {
                var byAddress = roots.ToDictionary(r => r.Address, StringComparer.OrdinalIgnoreCase);
                foreach (string a in p.Addresses)
                {
                    if (byAddress.TryGetValue(a, out var root)) Whole(root);
                    else if (a.EndsWith(']') && a.LastIndexOf('[') is var k && k > 0 && byAddress.TryGetValue(a[..k], out root))
                    {
                        var group = Group(root); int flat = FlatIndex(a.AsSpan(k + 1, a.Length - k - 2), group.Shape);
                        if (flat >= 0) One(root, group, flat);
                    }
                    if (limited) break;
                }
            }
            else if (parent is not null && p.Total != 0)
            {
                var group = Group(parent); bool same = p.Shape.AsSpan().SequenceEqual(group.Shape);
                if (same && p.Order is null && !p.Query.Descending) Whole(parent);
                else for (int row = 0; row < p.Total && !limited; row++)
                {
                    int width = p.Grid ? p.Columns : 1, first = p.Logical(row) * width;
                    for (int i = first; i < first + width && !limited; i++)
                    {
                        if (p.Mask is not null && !p.Mask.Contains(i)) continue;
                        int flat = same ? i : RemapFlat(i, p.Shape, group.Shape);
                        if (flat >= 0) One(parent, group, flat);
                    }
                }
            }
        }
        captured = next; plan = null;
        return snapshot = new(DateTime.Now, count, limited);

        CapturedRoot Group(Root r) => next.TryGetValue(r.Address, out var g) ? g : next[r.Address] = new(Shape(r));
        void Whole(Root r)
        {
            var g = Group(r); int size = g.Shape.Length == 0 ? 1 : Elements(r);
            if (g.Prefix.Length == 0 && g.Sparse is null)
            {
                int take = Math.Min(size, ElementBudget - count); g.Prefix = new LmValue[take];
                for (int i = 0; i < take; i++) g.Prefix[i] = ReadValue(r, g.Shape.Length == 0 ? -1 : i);
                count += take; limited = take < size;
            }
            else for (int i = g.Prefix.Length; i < size && !limited; i++) One(r, g, i);
        }
        void One(Root r, CapturedRoot g, int flat)
        {
            if (g.At(flat).HasValue) return; // a result may contain both a matching root and its matching cells
            if (count == ElementBudget) { limited = true; return; }
            (g.Sparse ??= []).Add(flat, ReadValue(r, g.Shape.Length == 0 ? -1 : flat)); count++;
        }
    }
}
