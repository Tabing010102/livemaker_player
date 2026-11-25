namespace LiveMaker.Player.Diagnostics;

internal readonly record struct RowInterval(int First, int Last);

/// <summary>Immutable, sorted inclusive ranges. All means the current query, including after a rebuild.</summary>
internal sealed class RowSet
{
    private readonly RowInterval[] ranges;
    internal bool IsAll { get; }
    internal static RowSet Empty { get; } = new([], false);
    internal static RowSet All { get; } = new([], true);
    private RowSet(RowInterval[] ranges, bool all) { this.ranges = ranges; IsAll = all; }
    internal int Count(int total) => IsAll ? total : ranges.Sum(r => r.Last - r.First + 1);
    internal IEnumerable<RowInterval> Intervals(int total) => IsAll ? total == 0 ? [] : [new(0, total - 1)] : ranges;
    internal bool Has(int row) => row >= 0 && (IsAll || Array.BinarySearch(ranges, new(row, row), Containing) >= 0);
    private static readonly IComparer<RowInterval> Containing = Comparer<RowInterval>.Create((a, b) => a.Last < b.First ? -1 : b.Last < a.First ? 1 : 0);
    internal IEnumerable<int> Indices(int total)
    { foreach (var r in Intervals(total)) for (int i = r.First; i <= r.Last; i++) yield return i; }
    internal static RowSet One(int i) => i < 0 ? Empty : new([new(i, i)], false);
    internal bool Same(RowSet other) => ReferenceEquals(this, other) || IsAll == other.IsAll && ranges.AsSpan().SequenceEqual(other.ranges);
    internal RowSet With(int first, int last, bool include, int total)
    {
        first = Math.Max(first, 0); last = Math.Min(last, total - 1); if (last < first) return this;
        if (first == 0 && last == total - 1) return include ? (IsAll ? All : new([new(first, last)], false)) : Empty;
        if (IsAll && include) return this;
        List<RowInterval> result = []; bool inserted = false;
        foreach (var r in Intervals(total))
        {
            if (include)
            {
                if (r.Last < first - 1) result.Add(r);
                else if (r.First > last + 1) { if (!inserted) { result.Add(new(first, last)); inserted = true; } result.Add(r); }
                else { first = Math.Min(first, r.First); last = Math.Max(last, r.Last); }
            }
            else if (r.Last < first || r.First > last) result.Add(r);
            else { if (r.First < first) result.Add(new(r.First, first - 1)); if (r.Last > last) result.Add(new(last + 1, r.Last)); }
        }
        if (include && !inserted) result.Add(new(first, last));
        return FromRanges(result);
    }
    internal static RowSet FromRanges(List<RowInterval> sorted) => sorted.Count == 0 ? Empty : new([.. sorted], false);
    internal static RowSet FromIndices(IEnumerable<int> indices)
    {
        List<RowInterval> found = [];
        foreach (int i in indices.Where(i => i >= 0).Order())
            if (found.Count != 0 && i <= found[^1].Last + 1) found[^1] = found[^1] with { Last = i };
            else found.Add(new(i, i));
        return FromRanges(found);
    }
}

/// <summary>Detached index map. An unsorted element view needs only its dimensions, even for a million rows.</summary>
internal sealed record BrowserRows(BrowserQuery Query, int Total, bool Grid, int Width, int[] Shape, int[]? Order,
    string[] Addresses, IReadOnlyDictionary<string, int> Locations)
{
    private Dictionary<int, int>? inverse; // only looked up on the game thread
    internal int Logical(int i) => Order?[i] ?? (Query.Descending ? Total - 1 - i : i);
    internal int Flat(int row, int column) => Grid ? Logical(row) * Width + Math.Clamp(column, 0, Width - 1) : Logical(row);
    internal int FindFlat(int flat)
    {
        if (flat < 0 || Grid && Width == 0) return -1;
        int logical = Grid ? flat / Width : flat;
        if (Order is not null) return (inverse ??= Order.Select((v, i) => (v, i)).ToDictionary()).GetValueOrDefault(logical, -1);
        return (uint)logical >= Total ? -1 : Query.Descending ? Total - 1 - logical : logical;
    }
    internal bool SameOrder(BrowserRows other) => Query.Parent == other.Query.Parent && Total == other.Total && Grid == other.Grid && Width == other.Width &&
        Query.Descending == other.Query.Descending && Shape.AsSpan().SequenceEqual(other.Shape) &&
        (Order is null) == (other.Order is null) && Order.AsSpan().SequenceEqual(other.Order) && Addresses.AsSpan().SequenceEqual(other.Addresses);
}

internal sealed record BrowserSelection(BrowserRows Rows, RowSet Chosen, int Focus, int Column)
{
    internal int Count => Chosen.Count(Rows.Total);
    internal int Primary => Chosen.Has(Focus) ? Focus : Chosen.Intervals(Rows.Total).Select(r => r.First).FirstOrDefault(-1);
    internal BrowserSelection Remap(BrowserRows next)
    {
        if (ReferenceEquals(Rows, next)) return this;
        int Map(int i) => i < 0 || i >= Rows.Total || Rows.Query.Parent != next.Query.Parent ? -1 : Rows.Query.Parent is null ?
            next.Locations.GetValueOrDefault(Rows.Addresses[i], -1) : next.FindFlat(Rows.Flat(i, Column));
        int col = Math.Clamp(Column, 0, Math.Max(0, next.Width - 1));
        if (!Rows.Grid && next.Grid && Primary >= 0 && next.Width > 0) col = Rows.Flat(Primary, 0) % next.Width;
        return new(next, Chosen.IsAll ? RowSet.All : RowSet.FromIndices(Chosen.Indices(Rows.Total).Select(Map)), Map(Focus), col);
    }
}
