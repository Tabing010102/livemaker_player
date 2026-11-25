using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Player.Diagnostics;

internal sealed partial class VariableInspector
{
    // A query plan stores addresses or logical indices, never lvalues. Unfiltered element views have
    // an implicit row order, so scrolling to index 999,999 costs the same as scrolling to index 0.
    private sealed class Plan(BrowserQuery query)
    {
        public readonly BrowserQuery Query = query;
        public readonly CategoryCount[] Counts = Enum.GetValues<VarCategory>().Select(_ => new CategoryCount(0, 0)).ToArray();
        public string[] Addresses = [];
        public Dictionary<string, int> Locations = new(StringComparer.OrdinalIgnoreCase);
        public int[]? Order;
        public HashSet<int>? Mask;
        public int Total, Columns, RecentRevision, LockRevision, StructureRevision;
        public string[] Headers = [];
        public int[] Shape = [];
        public bool Grid, CanGrid, Limited, HasTranslatedNames;
        public long ParentIdentity;
        public int Logical(int index) => Order?[index] ?? (Query.Descending ? Total - 1 - index : index);
        public BrowserRows Map() => new(Query, Total, Grid, Columns, Shape, Order, Addresses, Locations);
    }
    private Plan? plan;
    private BrowserRows? browserRows;
    private long browserVersion;
    internal long BrowseCalls { get; private set; }

    internal BrowserSlice Browse(BrowserRequest request, long? clock = null)
    {
        BrowseCalls++;
        var q = request.Query; long now = clock ?? Environment.TickCount64;
        bool indexChanged = UpdateIndex(); SampleChanges(now);
        var parent = q.Parent is null ? null : FindRoot(q.Parent);
        var parentRow = parent is null ? null : RootCell(parent).Row;
        bool missing = q.Parent is not null && parentRow?.Expandable != true;
        if (request.Rebuild || plan?.Query != q || indexChanged || plan.StructureRevision != structureRevision || parentRow is not null && !missing &&
            (plan.ParentIdentity != parentRow.Identity || !Shape(parent!).AsSpan().SequenceEqual(plan.Shape)) ||
            missing && plan.ParentIdentity != 0 || q.Category == VarCategory.Locked && plan.LockRevision != lockRevision || q.Category == VarCategory.Recent && plan.RecentRevision != recentRevision)
        {
            plan = BuildPlan(q, missing ? null : parent, now);
            var rows = plan.Map();
            if (browserRows?.Query != q || !browserRows.SameOrder(rows)) { browserRows = rows; browserVersion++; }
        }
        var p = plan!;
        int offset = Math.Clamp(request.Offset, 0, Math.Max(0, p.Total - 1)), count = Math.Clamp(request.Count, 0, Math.Min(256, p.Total - offset));
        var lines = new BrowserLine[count];
        for (int i = 0; i < count; i++)
        {
            int n = offset + i;
            if (parent is null) lines[i] = new("", [ReadAddress(p.Addresses[n], q.Category, now)]);
            else
            {
                int logical = p.Logical(n);
                var cells = new BrowserItem?[p.Grid ? p.Columns : 1];
                for (int col = 0; col < cells.Length; col++)
                {
                    int flat = p.Grid ? logical * p.Columns + col : logical;
                    if (p.Mask is null || p.Mask.Contains(flat)) cells[col] = ReadElement(parent, flat, q.Category, now);
                }
                lines[i] = new(p.Grid ? logical.ToString(CultureInfo.InvariantCulture) : cells[0]!.Index, cells);
            }
        }
        var mapped = missing ? null : request.Selection?.Remap(browserRows!);
        int located = -1; BrowserItem? selected = null;
        if (mapped is not null && (located = mapped.Primary) >= 0)
        {
            selected = parent is null ? ReadAddress(p.Addresses[located], q.Category, now) : ReadElement(parent, browserRows!.Flat(located, mapped.Column), q.Category, now);
        }
        else if (!missing && request.Locate is { } address && mapped is null)
        {
            located = parent is null ? p.Locations.GetValueOrDefault(address, -1) : LocateElement(p, parent, address);
            if (located >= 0)
            {
                selected = ReadAddress(address, q.Category, now);
                if (selected is null) located = -1;
            }
        }
        if (selected is { Row.Expandable: false, Missing: false }) Observe(selected.Row.Address, selected.Row.Value);
        UpdateCount(VarCategory.Locked, held.Count); UpdateCount(VarCategory.Recent, recent.Count);
        return new(offset, p.Total, lines, [.. p.Counts], located, selected,
            selected is not null && observed.TryGetValue(selected.Row.Address, out var options) ? [.. options] : [],
            parentRow is null ? null : Describe(parent, parentRow, "", now, q.Category), p.Headers, p.CanGrid, p.Grid, parent?.Table is not null,
            p.Shape.Length == 2, p.Limited, recentLimited, Package is not null, translationJob is null ? 100 : Volatile.Read(ref translationJob.Progress), indexError, browserVersion,
            browserRows!, mapped, mapped is { Count: > 1 } ? Summarize(mapped, parent, false) : null, missing, undo.Count != 0, redo.Count != 0, p.HasTranslatedNames);

        void UpdateCount(VarCategory cat, int total) => p.Counts[(int)cat] = new(Filtered(q) ? Math.Min(total, p.Counts[(int)cat].Matches) : total, total);
    }

    private static bool Filtered(BrowserQuery q) => q.Search.Length != 0 || q.Type != VarType.All;
    private static int LocateElement(Plan p, Root root, string address)
    {
        if (!address.StartsWith(root.Address + "[", StringComparison.OrdinalIgnoreCase) || !address.EndsWith(']')) return -1;
        var parts = address[(root.Address.Length + 1)..^1].Split(','); if (parts.Length != p.Shape.Length) return -1;
        int flat = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], CultureInfo.InvariantCulture, out int n) || (uint)n >= p.Shape[i]) return -1;
            flat = flat * p.Shape[i] + n;
        }
        if (p.Mask is not null && !p.Mask.Contains(flat)) return -1;
        int logical = p.Grid ? flat / p.Columns : flat;
        return p.Order is not null ? Array.IndexOf(p.Order, logical) : p.Query.Descending ? p.Total - 1 - logical : logical;
    }

    private BrowserItem ReadElement(Root root, int flat, VarCategory view, long now)
    {
        var row = Element(root, Coordinates(root, flat)).Row;
        return Describe(root, row, row.Address[root.Address.Length..], now, view);
    }
    private BrowserItem? ReadAddress(string address, VarCategory view, long now)
    {
        held.TryGetValue(address, out var entry);
        if (view == VarCategory.Locked && entry is not null)
            return Describe(null, entry.Row with { Value = Raw(entry.Value), Writable = !entry.Missing }, Suffix(entry.Row.Address), now, view);
        if (Suffix(address) is { Length: > 0 } index && FindRoot(address[..^index.Length]) is { } parent)
        {
            try { return Describe(parent, Resolve(address).Row, index, now, view); }
            catch (FormatException) { return null; }
        }
        return FindRoot(address) is { } root ? Describe(root, RootCell(root).Row, "", now, view) : null;
        static string Suffix(string a) => a.EndsWith(']') && a.LastIndexOf('[') is var bracket && bracket > 0 ? a[bracket..] : "";
    }

    private sealed class Criteria(BrowserQuery q, VariableTranslationIndex? index)
    {
        private readonly double? number = double.TryParse(q.Search, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;
        public bool Name(string name) => q.Match != VarMatch.Value && name.Contains(q.Search, StringComparison.OrdinalIgnoreCase);
        public bool Type(VarType type) => q.Type == VarType.All || q.Type == type;
        public bool Value(LmValue v) => q.Match != VarMatch.Name && (q.Search.Length == 0 || v.Type switch
        {
            OperandType.Integer or OperandType.Float => number == v.AsFloat(),
            OperandType.Boolean => bool.TryParse(q.Search, out var b) ? v.AsBool() == b : q.Search == (v.AsBool() ? "1" : "0"),
            OperandType.String => index?.Matches(v.AsString(), q.Search, q.Text) ?? v.AsString().Contains(q.Search, StringComparison.OrdinalIgnoreCase), _ => false
        });
        public bool Scalar(LmValue v, bool name) => Type(v.Type switch { OperandType.Float => VarType.Float, OperandType.Boolean => VarType.Boolean,
            OperandType.String => VarType.String, _ => VarType.Integer }) && (q.Search.Length == 0 || name || Value(v));
    }

    private Plan BuildPlan(BrowserQuery q, Root? parent, long now)
    {
        var p = new Plan(q) { LockRevision = lockRevision, RecentRevision = recentRevision, StructureRevision = structureRevision,
            HasTranslatedNames = parent is null && Package?.Variables?.HasRootTranslations == true };
        var criteria = new Criteria(q, textIndex);
        var roots = Roots().DistinctBy(r => r.Address, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var root in roots)
        {
            int cat = (int)SplitAddress(root.Address).Category; p.Counts[cat] = p.Counts[cat] with { Total = p.Counts[cat].Total + 1 };
        }
        p.Counts[0] = new(0, roots.Length);
        if (q.Parent is not null && parent is null)
        {
            if (!Filtered(q)) for (int i = 0; i < p.Counts.Length; i++) p.Counts[i] = p.Counts[i] with { Matches = p.Counts[i].Total };
            return p;
        }
        if (parent is not null)
        {
            p.Shape = Shape(parent); p.ParentIdentity = RootCell(parent).Row.Identity;
            p.CanGrid = parent.Table is not null || p.Shape.Length == 2 && p.Shape[1] <= 64;
            p.Grid = p.CanGrid && (q.Grid ?? true);
            var aliases = parent.Table is { } table ? table.Fields.Select(f => NameAlias(VarCategory.Table, table.Name, f.Name)).ToArray() : [];
            p.HasTranslatedNames = aliases.Any(a => a.Length > 0);
            if (p.CanGrid)
            {
                p.Columns = p.Shape[1];
                p.Headers = parent.Table is { } t ? t.Fields.Select((f, i) => f.Name + (aliases[i].Length == 0 ? "" : " · " + aliases[i]) + " (" + VariableLabels.ScalarType(ui, f.Type.ToString()) + ")").ToArray() :
                    Enumerable.Range(0, p.Columns).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
            }
            int count = Elements(parent); p.Total = p.Grid ? p.Shape[0] : count;
            if (Filtered(q))
            {
                var hits = new List<int>(); int end = Math.Min(count, ElementBudget); p.Limited = end != count;
                for (int flat = 0; flat < end; flat++)
                {
                    bool name = q.Search.Length != 0 && q.Match != VarMatch.Value && (criteria.Name(Subscript(parent, flat)) || parent.Table is { } t &&
                        (criteria.Name(t.Fields[flat % p.Columns].Name) || criteria.Name(aliases[flat % p.Columns])));
                    if (criteria.Scalar(ReadValue(parent, flat), name)) hits.Add(flat);
                }
                if (p.Grid) { p.Mask = hits.ToHashSet(); p.Order = hits.Select(f => f / p.Columns).Distinct().ToArray(); }
                else p.Order = [.. hits];
                p.Total = p.Order.Length;
            }
            // Flat offsets already order tuples numerically by each dimension, including filtered hits.
            if (q.Sort is not (VarColumn.Default or VarColumn.Index or VarColumn.Name))
            {
                var sequence = p.Order ?? Enumerable.Range(0, p.Total).ToArray();
                int Flat(int logical) => p.Grid ? logical * p.Columns + Math.Clamp(q.SortCell, 0, p.Columns - 1) : logical;
                if (q.Sort is VarColumn.Value or VarColumn.Grid) p.Order = sequence.OrderBy(n => ReadValue(parent, Flat(n)), ValueComparer.Instance).ToArray();
                else if (q.Sort == VarColumn.TranslatedName) p.Order = OrderAliases(sequence, n => aliases.Length == 0 ? "" : aliases[Flat(n) % aliases.Length], q.Descending).ToArray();
                else p.Order = sequence.OrderBy(n => SortText(ReadElement(parent, Flat(n), q.Category, now), q.Sort), StringComparer.OrdinalIgnoreCase).ToArray();
            }
            if (q.Descending && q.Sort != VarColumn.TranslatedName && p.Order is not null) Array.Reverse(p.Order);
            for (int i = 0; i < p.Counts.Length; i++) p.Counts[i] = p.Counts[i] with { Matches = !Filtered(q) ? p.Counts[i].Total : p.Total > 0 && (i == 0 || i == (int)SplitAddress(parent.Address).Category) ? 1 : 0 };
            return p;
        }

        var rows = new List<BrowserItem>();
        int budget = ElementBudget;
        bool special = q.Category is VarCategory.Locked or VarCategory.Recent;
        foreach (var root in roots.OrderByDescending(r => SplitAddress(r.Address).Category == q.Category))
        {
            var (category, shortName, _) = SplitAddress(root.Address); bool include = category == q.Category || q.Category == VarCategory.All;
            var row = RootCell(root).Row; bool name = criteria.Name(row.Address) || criteria.Name(NameAlias(category, shortName));
            bool matched = row.Expandable ? criteria.Type(VariableLabels.Kind(row.Type)) && (q.Search.Length == 0 || name) : criteria.Scalar(root.Ref!.Value, name);
            if (matched && include) rows.Add(Describe(root, row, "", now, q.Category));
            if (row.Expandable && q.Search.Length > 0 && q.Match != VarMatch.Name && q.Type is not (VarType.Array or VarType.Table) && !special)
            {
                int count = Elements(root), end = Math.Min(count, budget); budget -= end; p.Limited |= end != count;
                for (int flat = 0; flat < end; flat++)
                {
                    if (!criteria.Scalar(ReadValue(root, flat), false)) continue;
                    matched = true;
                    if (include) rows.Add(ReadElement(root, flat, q.Category, now));
                }
            }
            if (matched)
            {
                p.Counts[(int)category] = p.Counts[(int)category] with { Matches = p.Counts[(int)category].Matches + 1 };
                p.Counts[0] = p.Counts[0] with { Matches = p.Counts[0].Matches + 1 };
            }
        }
        IEnumerable<string> specialKeys = Filtered(q) ? held.Keys.Union(recent.Keys, StringComparer.OrdinalIgnoreCase) : q.Category switch
            { VarCategory.Locked => held.Keys, VarCategory.Recent => recent.Keys, _ => [] };
        foreach (var address in specialKeys)
        {
            var item = ReadAddress(address, held.ContainsKey(address) && q.Category != VarCategory.Recent ? VarCategory.Locked : q.Category, now);
            if (item is null || item.Row.Expandable || !criteria.Type(VariableLabels.Kind(item.Row.Type)) ||
                q.Search.Length != 0 && !criteria.Name(address) && !criteria.Name(item.TranslatedName) && !criteria.Value(SortValue(item))) continue;
            foreach (var cat in new[] { VarCategory.Locked, VarCategory.Recent })
                if (cat == VarCategory.Locked ? held.ContainsKey(address) : recent.ContainsKey(address)) p.Counts[(int)cat] = p.Counts[(int)cat] with { Matches = p.Counts[(int)cat].Matches + 1 };
            if (special && (q.Category == VarCategory.Locked ? held.ContainsKey(address) : recent.ContainsKey(address))) rows.Add(item);
        }
        var sorted = q.Sort switch
        {
            VarColumn.Default when q.Category == VarCategory.Recent => rows.OrderByDescending(r => r.Changed),
            VarColumn.Default => rows.OrderBy(r => r.Category).ThenBy(r => r.Name, NameOrder),
            VarColumn.Name => rows.OrderBy(r => r.Name, NameOrder),
            VarColumn.TranslatedName => OrderAliases(rows, r => r.TranslatedName, q.Descending),
            VarColumn.Value => rows.OrderBy(SortValue, ValueComparer.Instance),
            VarColumn.Locked => rows.OrderBy(r => r.Locks),
            _ => rows.OrderBy(r => SortText(r, q.Sort), StringComparer.OrdinalIgnoreCase)
        };
        p.Addresses = (q.Descending && q.Sort != VarColumn.TranslatedName ? sorted.Reverse() : sorted).Select(r => r.Row.Address).ToArray();
        p.Locations = p.Addresses.Select((a, i) => (a, i)).ToDictionary(StringComparer.OrdinalIgnoreCase); p.Total = p.Addresses.Length;
        return p;
    }

    private static LmValue SortValue(BrowserItem r) => r.Row.Type switch
    { "Integer" => int.Parse(r.Row.Value, CultureInfo.InvariantCulture), "Float" => double.Parse(r.Row.Value, CultureInfo.InvariantCulture), "Boolean" => r.Row.Value == "TRUE", _ => LmValue.From(r.Row.Value) };
    private string SortText(BrowserItem r, VarColumn col) => col switch { VarColumn.Type => r.Type, VarColumn.Field => r.Field,
        VarColumn.Parallel => r.Original ?? r.Translation ?? "", VarColumn.Locked => r.Locks.ToString("D8", CultureInfo.InvariantCulture),
        VarColumn.Location => r.Position, VarColumn.Category => VariableLabels.Category(ui, r.Category), _ => r.Name };

    private static IOrderedEnumerable<T> OrderAliases<T>(IEnumerable<T> values, Func<T, string> alias, bool descending)
    {
        var nonemptyFirst = values.OrderBy(v => alias(v).Length == 0);
        return descending ? nonemptyFirst.ThenByDescending(alias, NameOrder) : nonemptyFirst.ThenBy(alias, NameOrder);
    }
    private static readonly IComparer<string> NameOrder = Comparer<string>.Create(CompareNames);
    private static int CompareNames(string left, string right)
    {
        int i = 0, j = 0;
        while (i < left.Length && j < right.Length)
        {
            int a = Digit(left, i), b = Digit(right, j);
            if (a < 0 && b < 0)
            {
                int start = i;
                do { i++; j++; } while (i < left.Length && j < right.Length && Digit(left, i) < 0 && Digit(right, j) < 0);
                int length = i - start;
                int text = left.AsSpan(start, length).CompareTo(right.AsSpan(j - length, length), StringComparison.OrdinalIgnoreCase);
                if (text != 0) return text;
                continue;
            }
            // All decimal scripts (e.g. 9 and ９) occupy the same position relative to punctuation/letters.
            if (a < 0 || b < 0) return a < 0 ? left[i] - '0' : '0' - right[j];

            // Compare significant lengths first, then digit values, without parsing or overflowing an integer.
            while (a == 0) a = Advance(left, ref i);
            while (b == 0) b = Advance(right, ref j);
            int digits = 0;
            while (a >= 0 && b >= 0)
            {
                if (digits == 0) digits = a - b;
                a = Advance(left, ref i); b = Advance(right, ref j);
            }
            if (a >= 0 || b >= 0) return a >= 0 ? 1 : -1;
            if (digits != 0) return digits;
        }
        return (left.Length - i).CompareTo(right.Length - j);

        static int Digit(string s, int at) => at == s.Length ? -1 : CharUnicodeInfo.GetDecimalDigitValue(s, at);
        static int Advance(string s, ref int at) { at += char.IsHighSurrogate(s[at]) ? 2 : 1; return Digit(s, at); }
    }
    private sealed class ValueComparer : IComparer<LmValue>
    {
        public static readonly ValueComparer Instance = new();
        public int Compare(LmValue x, LmValue y) => x.Type == OperandType.String || y.Type == OperandType.String ?
            x.Type == y.Type ? StringComparer.OrdinalIgnoreCase.Compare(x.AsString(), y.AsString()) : (x.Type == OperandType.String ? 1 : -1) : x.AsFloat().CompareTo(y.AsFloat());
    }
}
