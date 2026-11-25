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
        public BrowserQuery Query = query;
        public readonly BrowserQuery Requested = query;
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
        if (request.Rebuild || plan is null || plan.Query != q && plan.Requested != q || indexChanged ||
            parentRow is not null && !missing && (plan.ParentIdentity == 0 || q.Compare == VarCompare.All && plan.ParentIdentity != parentRow.Identity || !Shape(parent!).AsSpan().SequenceEqual(plan.Shape)) ||
            missing && plan.ParentIdentity != 0 || q.Compare == VarCompare.All && (plan.StructureRevision != structureRevision ||
                q.Category == VarCategory.Locked && plan.LockRevision != lockRevision || q.Category == VarCategory.Recent && plan.RecentRevision != recentRevision))
        {
            plan = BuildPlan(q, missing ? null : parent, now);
            var rows = plan.Map();
            if (browserRows?.Query != rows.Query || !browserRows.SameOrder(rows)) { browserRows = rows; browserVersion++; }
        }
        var p = plan!; q = p.Query;
        int offset = Math.Clamp(request.Offset, 0, Math.Max(0, p.Total - 1)), count = Math.Clamp(request.Count, 0, Math.Min(256, p.Total - offset));
        var lines = new BrowserLine[count];
        for (int i = 0; i < count; i++)
        {
            int n = offset + i;
            if (parent is null) lines[i] = new("", [ReadAddress(p.Addresses[n], q.Category, now, q.Compare)]);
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
            if (parent is null) selected = ReadAddress(p.Addresses[located], q.Category, now, q.Compare);
            else if (browserRows!.Flat(located, mapped.Column) is var flat && (p.Mask is null || p.Mask.Contains(flat))) selected = ReadElement(parent, flat, q.Category, now);
        }
        else if (!missing && request.Locate is { } address && mapped is null)
        {
            located = parent is null ? p.Locations.GetValueOrDefault(address, -1) : LocateElement(p, parent, address);
            if (located >= 0)
            {
                selected = ReadAddress(address, q.Category, now, q.Compare);
                if (selected is null) located = -1;
            }
        }
        if (selected is { Row.Expandable: false, Missing: false }) Observe(selected.Row.Address, selected.Row.Value);
        UpdateCount(VarCategory.Locked, held.Count); UpdateCount(VarCategory.Recent, recent.Count);
        return new(offset, p.Total, lines, [.. p.Counts], located, selected,
            selected is not null && observed.TryGetValue(selected.Row.Address, out var options) ? [.. options] : [],
            parentRow is null ? null : Describe(parent, parentRow, "", now, q.Category), p.Headers, p.CanGrid, p.Grid, parent?.Table is not null,
            p.Shape.Length == 2, p.Limited, recentLimited, Package is not null, translationJob is null ? 100 : Volatile.Read(ref translationJob.Progress), indexError, browserVersion,
            browserRows!, mapped, mapped is { Count: > 1 } ? Summarize(mapped, parent, false) : null, missing, undo.Count != 0, redo.Count != 0, p.HasTranslatedNames, snapshot);

        void UpdateCount(VarCategory cat, int total) => p.Counts[(int)cat] = new(q.Filtered ? Math.Min(total, p.Counts[(int)cat].Matches) : total, total);
    }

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
    private BrowserItem? ReadAddress(string address, VarCategory view, long now, VarCompare compare)
    {
        held.TryGetValue(address, out var entry);
        if (view == VarCategory.Locked && entry is not null && compare == VarCompare.All)
            return Describe(null, entry.Row with { Value = Raw(entry.Value), Writable = !entry.Missing }, Suffix(entry.Row.Address), now, view);
        if (Suffix(address) is { Length: > 0 } index && FindRoot(address[..^index.Length]) is { } parent)
        {
            try { return Describe(parent, Resolve(address).Row, index, now, view); }
            catch (FormatException) { return null; }
        }
        return FindRoot(address) is { } root ? Describe(root, RootCell(root).Row, "", now, view) : null;
        static string Suffix(string a) => a.EndsWith(']') && a.LastIndexOf('[') is var bracket && bracket > 0 ? a[bracket..] : "";
    }

    private Plan BuildPlan(BrowserQuery q, Root? parent, long now)
    {
        var p = new Plan(q) { LockRevision = lockRevision, RecentRevision = recentRevision, StructureRevision = structureRevision,
            HasTranslatedNames = parent is null && Package?.Variables?.HasRootTranslations == true };
        if (snapshot is null && q.Compare != VarCompare.All) q = p.Query = q with { Compare = VarCompare.All };
        var criteria = new Criteria(q, textIndex);
        var roots = Roots().DistinctBy(r => r.Address, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var root in roots)
        {
            int cat = (int)SplitAddress(root.Address).Category; p.Counts[cat] = p.Counts[cat] with { Total = p.Counts[cat].Total + 1 };
        }
        p.Counts[0] = new(0, roots.Length);
        if (q.Parent is not null && parent is null)
        {
            if (!q.Filtered) for (int i = 0; i < p.Counts.Length; i++) p.Counts[i] = p.Counts[i] with { Matches = p.Counts[i].Total };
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
            bool vector = parent.IsArray && p.Shape.Length == 1, matrix = p.Shape.Length == 2;
            KeepSort(q.Sort switch { VarColumn.Default or VarColumn.Index => true, VarColumn.Grid => p.Grid && (uint)q.SortCell < p.Columns,
                VarColumn.Value or VarColumn.Locked => !p.Grid, VarColumn.Field => !p.Grid && matrix,
                VarColumn.TranslatedName => !p.Grid && p.HasTranslatedNames, VarColumn.Parallel => vector && Package is not null,
                VarColumn.Snapshot => !p.Grid && q.Compare != VarCompare.All, _ => false });
            int count = Elements(parent); p.Total = p.Grid && count != 0 ? p.Shape[0] : count;
            var (cat, shortName, _) = SplitAddress(parent.Address);
            bool parentName = criteria.Name(parent.Address) || criteria.Name(NameAlias(cat, shortName));
            bool uniformMatch = parent.IsArray && criteria.Type(VariableLabels.Kind((parent.Ref?.Variable?.Type ?? OperandType.Boolean).ToString()));
            bool allTypes = q.Type is VarType.All or VarType.Array or VarType.Table || uniformMatch;
            // A parent-name match covers every subscript, even in million-element containers. Keep
            // the implicit order when no per-cell predicate is needed; the limit is a scan budget.
            if (parent.IsArray && !uniformMatch) { p.Order = []; p.Total = 0; }
            else if (q.Compare != VarCompare.All || !allTypes || q.Search.Length != 0 && !parentName)
            {
                var hits = new List<int>(); int remaining = ElementBudget;
                foreach (var (flat, before) in Candidates(parent, p.Shape, q.Compare, ref remaining, p))
                {
                    if (criteria.Scalar(ReadValue(parent, flat), criteria.ElementName(parent, flat, aliases, parentName), before)) hits.Add(flat);
                }
                if (q.Compare != VarCompare.All) hits.Sort(); // sparse baselines may have been captured in display order
                if (p.Grid) { p.Mask = hits.ToHashSet(); p.Order = hits.Select(f => f / p.Columns).Distinct().ToArray(); }
                else p.Order = [.. hits];
                p.Total = p.Order.Length;
            }
            SortElements(p, parent, aliases, now);
            for (int i = 0; i < p.Counts.Length; i++) p.Counts[i] = p.Counts[i] with { Matches = !q.Filtered ? p.Counts[i].Total : p.Total > 0 && (i == 0 || i == (int)cat) ? 1 : 0 };
            return p;
        }

        KeepSort(q.Sort switch { VarColumn.Index or VarColumn.Field or VarColumn.Grid => false, VarColumn.Parallel => Package is not null,
            VarColumn.TranslatedName => p.HasTranslatedNames, VarColumn.Snapshot => q.Compare != VarCompare.All, _ => true });
        var rows = new List<BrowserItem>();
        int budget = ElementBudget;
        bool special = q.Category is VarCategory.Locked or VarCategory.Recent;
        foreach (var root in roots.OrderByDescending(r => SplitAddress(r.Address).Category == q.Category))
        {
            var (category, shortName, _) = SplitAddress(root.Address); bool include = category == q.Category || q.Category == VarCategory.All;
            var row = RootCell(root).Row; bool name = criteria.Name(row.Address) || criteria.Name(NameAlias(category, shortName));
            bool matched = row.Expandable ? q.Compare == VarCompare.All && criteria.Type(VariableLabels.Kind(row.Type)) && (q.Search.Length == 0 || name) :
                criteria.Scalar(root.Ref!.Value, name, SnapshotValue(root.Address, ""));
            if (matched && include) rows.Add(Describe(root, row, "", now, q.Category));
            if (row.Expandable && q.Type is not (VarType.Array or VarType.Table) && (q.Compare != VarCompare.All || q.Search.Length > 0 && q.Match != VarMatch.Name && !special))
            {
                var aliases = q.Compare != VarCompare.All && criteria.CanMatchName && root.Table is { } t ? t.Fields.Select(f => NameAlias(category, shortName, f.Name)).ToArray() : [];
                foreach (var (flat, before) in Candidates(root, Shape(root), q.Compare, ref budget, p))
                {
                    bool cellName = q.Compare != VarCompare.All && criteria.ElementName(root, flat, aliases, name);
                    if (!criteria.Scalar(ReadValue(root, flat), cellName, before)) continue;
                    matched = true;
                    if (include) rows.Add(ReadElement(root, flat, q.Category, now));
                    else break; // category counts denote roots, not the number of matching cells
                }
            }
            if (matched)
            {
                p.Counts[(int)category] = p.Counts[(int)category] with { Matches = p.Counts[(int)category].Matches + 1 };
                p.Counts[0] = p.Counts[0] with { Matches = p.Counts[0].Matches + 1 };
            }
        }
        IEnumerable<string> specialKeys = q.Filtered ? held.Keys.Union(recent.Keys, StringComparer.OrdinalIgnoreCase) : q.Category switch
            { VarCategory.Locked => held.Keys, VarCategory.Recent => recent.Keys, _ => [] };
        foreach (var address in specialKeys)
        {
            var item = ReadAddress(address, held.ContainsKey(address) && q.Category != VarCategory.Recent ? VarCategory.Locked : q.Category, now, q.Compare);
            if (item is null || item.Row.Expandable || q.Compare != VarCompare.All && item.Missing ||
                !criteria.Scalar(SortValue(item), MatchesSpecialName(item), item.Snapshot)) continue;
            foreach (var cat in new[] { VarCategory.Locked, VarCategory.Recent })
                if (cat == VarCategory.Locked ? held.ContainsKey(address) : recent.ContainsKey(address)) p.Counts[(int)cat] = p.Counts[(int)cat] with { Matches = p.Counts[(int)cat].Matches + 1 };
            if (special && (q.Category == VarCategory.Locked ? held.ContainsKey(address) : recent.ContainsKey(address))) rows.Add(item);
        }
        p.Addresses = SortRoots(rows, q, now).Select(r => r.Row.Address).ToArray();
        p.Locations = p.Addresses.Select((a, i) => (a, i)).ToDictionary(StringComparer.OrdinalIgnoreCase); p.Total = p.Addresses.Length;
        return p;

        void KeepSort(bool valid) { if (!valid) q = p.Query = q.DefaultOrder(); }
        bool MatchesSpecialName(BrowserItem item)
        {
            if (!criteria.CanMatchName) return false;
            if (criteria.Name(item.Row.Address) || criteria.Name(item.TranslatedName) || criteria.Name(item.Field)) return true;
            if (item.Category != VarCategory.Table || item.Index.Length == 0) return false;
            return criteria.Name(NameAlias(VarCategory.Table, SplitAddress(item.Row.Address[..^item.Index.Length]).Name));
        }
    }

    private IEnumerable<(int Flat, LmValue? Before)> Candidates(Root root, int[] shape, VarCompare compare, ref int budget, Plan p)
    {
        if (compare != VarCompare.All) return captured.TryGetValue(root.Address, out var group) ?
            group.Existing(shape).Select(cell => (cell.Flat, (LmValue?)cell.Before)) : [];
        int count = Elements(root), take = Math.Min(count, budget); budget -= take; p.Limited |= take < count;
        return Enumerable.Range(0, take).Select(flat => (flat, (LmValue?)null));
    }

    private static LmValue SortValue(BrowserItem r) => r.Row.Type switch
    { "Integer" => int.Parse(r.Row.Value, CultureInfo.InvariantCulture), "Float" => double.Parse(r.Row.Value, CultureInfo.InvariantCulture), "Boolean" => r.Row.Value == "TRUE", _ => LmValue.From(r.Row.Value) };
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
}
