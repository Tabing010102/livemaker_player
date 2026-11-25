using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Player.Diagnostics;

internal sealed partial class VariableInspector
{
    private readonly record struct ValueKey(int Group, double Number, string? Text = null) : IComparable<ValueKey>
    {
        public static ValueKey Scalar(LmValue v) => v.Type switch
        { OperandType.Boolean => new(1, v.AsBool() ? 1 : 0), OperandType.String => new(2, 0, v.AsString()), _ => new(0, v.AsFloat()) };
        public int CompareTo(ValueKey other) => Group != other.Group ? Group.CompareTo(other.Group) : Group == 2 ? NameOrder.Compare(Text, other.Text) : Number.CompareTo(other.Number);
    }

    private static IOrderedEnumerable<T> Ordered<T, K>(IEnumerable<T> values, Func<T, K> key, bool descending, IComparer<K>? comparer = null) =>
        descending ? values.OrderByDescending(key, comparer) : values.OrderBy(key, comparer);

    private static IOrderedEnumerable<T> TextOrder<T>(IEnumerable<T> values, Func<T, string?> key, bool descending)
    {
        return values.OrderBy(key, Comparer<string?>.Create((a, b) => string.IsNullOrEmpty(a) ? (string.IsNullOrEmpty(b) ? 0 : 1) :
            string.IsNullOrEmpty(b) ? -1 : descending ? NameOrder.Compare(b, a) : NameOrder.Compare(a, b)));
    }

    private IEnumerable<BrowserItem> SortRoots(List<BrowserItem> rows, BrowserQuery q, long now)
    {
        static string Name(BrowserItem r) => SplitAddress(r.Row.Address).Name; // display names can contain a localized frame-depth suffix
        static (VarType, VarType, int) TypeKey(BrowserItem r) => r.Row.Type.EndsWith("[]", StringComparison.Ordinal)
            ? (VarType.Array, VariableLabels.Kind(r.Row.Type[..^2]), r.ElementCount) : (VariableLabels.Kind(r.Row.Type), VarType.All, 0);
        string Position(BrowserItem r)
        {
            if (q.Category == VarCategory.Recent) return ((now - r.Changed) / 1000).ToString(CultureInfo.InvariantCulture);
            if (q.Category != VarCategory.Locked || !held.TryGetValue(r.Row.Address, out var entry)) return r.Position;
            return entry.Missing ? "missing" : entry.Handle is null ? "frame" : entry.Blocked == 0 ? "active" : entry.Blocked.ToString(CultureInfo.InvariantCulture) + " blocked";
        }
        // A single ordinary category's natural root key reduces to the name.
        var column = q.Sort == VarColumn.Default && q.Category is > VarCategory.All and < VarCategory.Locked ? VarColumn.Name : q.Sort;
        var sorted = column switch
        {
            VarColumn.Default when q.Category == VarCategory.Recent => rows.OrderByDescending(r => r.Changed),
            VarColumn.Name => Ordered(rows, Name, q.Descending, NameOrder),
            VarColumn.Type => Ordered(rows, TypeKey, q.Descending),
            VarColumn.Value => Ordered(rows, r => r.Row.Expandable ? new ValueKey(3, r.ElementCount) : ValueKey.Scalar(SortValue(r)), q.Descending),
            VarColumn.Snapshot => Ordered(rows, r => ValueKey.Scalar(r.Snapshot!.Value), q.Descending),
            VarColumn.Locked => Ordered(rows, r => r.Locks, !q.Descending),
            VarColumn.Location => TextOrder(rows, Position, q.Descending),
            VarColumn.Parallel => TextOrder(rows, r => r.Original ?? r.Translation, q.Descending),
            VarColumn.TranslatedName => TextOrder(rows, r => r.TranslatedName, q.Descending),
            _ => Ordered(rows, r => r.Category, q.Descending)
        };
        if (column != VarColumn.Name) sorted = sorted.ThenBy(Name, NameOrder);
        return sorted.ThenBy(r => r.Category).ThenBy(r => r.Row.Address, NameOrder);
    }

    private void SortElements(Plan p, Root parent, string[] aliases, long now)
    {
        var q = p.Query;
        if (q.Sort is VarColumn.Default or VarColumn.Index)
        {
            // Natural order needs no row map even when a million-element index column is reversed.
            if (q.Descending && p.Order is not null) Array.Reverse(p.Order);
            return;
        }
        IEnumerable<int> rows = p.Order ?? Enumerable.Range(0, p.Total);
        int Flat(int row) => p.Grid ? row * p.Columns + q.SortCell : row;
        BrowserItem Item(int row) => ReadElement(parent, Flat(row), q.Category, now);
        var sorted = q.Sort switch
        {
            VarColumn.Grid or VarColumn.Value => Ordered(rows, i => ValueKey.Scalar(ReadValue(parent, Flat(i))), q.Descending),
            VarColumn.Snapshot => Ordered(rows, i => ValueKey.Scalar(Item(i).Snapshot!.Value), q.Descending),
            VarColumn.Field => Ordered(rows, i => Flat(i) % p.Shape[1], q.Descending),
            VarColumn.TranslatedName => TextOrder(rows, i => aliases[Flat(i) % aliases.Length], q.Descending),
            VarColumn.Locked => Ordered(rows, i => held.Count != 0 && held.ContainsKey(parent.Address + Subscript(parent, Flat(i))), !q.Descending),
            VarColumn.Parallel => TextOrder(rows, i => { var r = Item(i); return r.Original ?? r.Translation; }, q.Descending),
            _ => throw new InvalidOperationException("Unsupported element sort column: " + q.Sort)
        };
        p.Order = sorted.ThenBy(i => i).ToArray();
    }
}
