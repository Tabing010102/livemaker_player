using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Player.Diagnostics;

internal sealed record ControlVariableQuery(string Search = "", string Category = "all", string Type = "all", string Match = "name",
    string? Parent = null, int Offset = 0, int Limit = 80);

internal sealed record ControlVariableRow(string Address, string Category, bool Persistent, string Context, string Type, string Value,
    bool Writable, bool Expandable, bool Locked, string? LockValue = null, string? TranslatedName = null, string? Field = null);

internal sealed record ControlVariablePage(int Total, int Offset, int Limit, bool HasMore, bool Limited, ControlVariableRow[] Rows,
    IReadOnlyDictionary<string, int> Counts);

internal sealed record ControlVariableLock(string Address, string Category, bool Persistent, string Context, string Type, string Value,
    bool Missing, long Blocked);

internal sealed partial class VariableInspector
{
    internal ControlVariableRow ControlGet(string address)
    {
        Cell cell = Resolve(address);
        return ControlRow(cell, FindRoot(ParentAddress(cell.Row.Address)));
    }

    internal ControlVariablePage ControlFind(ControlVariableQuery query)
    {
        if (query.Offset < 0) throw new FormatException(ui[UiText.Offset]);
        if (query.Limit is < 1 or > 500) throw new FormatException("Limit must be between 1 and 500.");
        Root? parent = query.Parent is null ? null : FindRoot(query.Parent);
        if (query.Parent is not null && parent is null) throw new FormatException(ui.Format(UiText.Gone, query.Parent));
        if (parent is { } parentRoot && !parentRoot.IsArray && parentRoot.Table is null) throw new FormatException(ui[UiText.SelectArray]);

        SampleChanges(Environment.TickCount64);
        var roots = Roots().DistinctBy(r => r.Address, StringComparer.OrdinalIgnoreCase).ToArray();
        bool specialCategory = query.Category.Equals("locked", StringComparison.OrdinalIgnoreCase) || query.Category.Equals("recent", StringComparison.OrdinalIgnoreCase);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["all"] = roots.Length, ["global"] = 0, ["status"] = 0, ["local"] = 0, ["auto"] = 0,
            ["system"] = 0, ["frame"] = 0, ["table"] = 0, ["locked"] = held.Count, ["recent"] = recent.Count, ["persistent"] = 0
        };
        foreach (var root in roots)
        {
            string category = ControlCategory(root, null);
            if (counts.ContainsKey(category)) counts[category]++;
            if (Persistent(root)) counts["persistent"]++;
        }

        var rows = new List<ControlVariableRow>();
        int budget = ElementBudget;
        bool limited = false;
        if (specialCategory)
        {
            if (query.Category.Equals("locked", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Held entry in held.Values)
                {
                    Cell? cell = TryCell(entry.Row.Address);
                    ControlVariableRow row = cell is { } current ? ControlRow(current, FindRoot(ParentAddress(current.Row.Address))) : MissingControlRow(entry);
                    if (Matches(row, query)) rows.Add(row);
                }
            }
            else
            {
                foreach (string address in recent.Keys)
                    if (TryCell(address) is { } cell)
                    {
                        ControlVariableRow row = ControlRow(cell, FindRoot(ParentAddress(cell.Row.Address)));
                        if (Matches(row, query)) rows.Add(row);
                    }
            }
        }
        else if (parent is { } selectedParent)
        {
            int totalElements = Elements(selectedParent);
            int scan = Math.Min(totalElements, budget);
            limited = scan < totalElements;
            for (int flat = 0; flat < scan; flat++)
            {
                ControlVariableRow row = ControlRow(Element(selectedParent, Coordinates(selectedParent, flat)), selectedParent);
                if (Matches(row, query)) rows.Add(row);
            }
        }
        else
        {
            foreach (var root in roots)
            {
                ControlVariableRow row = ControlRow(RootCell(root), root);
                if (Matches(row, query)) rows.Add(row);
                if (!row.Expandable || query.Match.Equals("name", StringComparison.OrdinalIgnoreCase)) continue;
                int totalElements = Elements(root);
                int scan = Math.Min(totalElements, budget);
                budget -= scan;
                limited |= scan < totalElements;
                for (int flat = 0; flat < scan; flat++)
                {
                    ControlVariableRow child = ControlRow(Element(root, Coordinates(root, flat)), root);
                    if (Matches(child, query)) rows.Add(child);
                }
            }
        }

        rows.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Address, right.Address));
        int total = rows.Count;
        int offset = Math.Min(query.Offset, total);
        var page = rows.Skip(offset).Take(query.Limit).ToArray();
        return new(total, offset, query.Limit, offset + page.Length < total, limited, page, counts);

    }

    internal ControlVariableLock[] ControlLocks()
    {
        return held.Values.OrderBy(h => h.Row.Address, StringComparer.OrdinalIgnoreCase).Select(entry =>
        {
            Cell? cell = TryCell(entry.Row.Address);
            VariableRow row = cell?.Row ?? entry.Row;
            Root? root = FindRoot(ParentAddress(entry.Row.Address));
            return new ControlVariableLock(row.Address, ControlCategory(root, cell), Persistent(root), row.Context,
                ControlType(row, root), Raw(entry.Value), entry.Missing, entry.Blocked);
        }).ToArray();
    }

    private ControlVariableRow ControlRow(Cell cell, Root? root)
    {
        VariableRow row = cell.Row;
        string category = ControlCategory(root, cell);
        bool persistent = Persistent(root);
        string? field = cell.Field?.Name;
        string? translated = category == "table" && root?.Table is { } table
            ? NameAlias(VarCategory.Table, table.Name, field) : NameAlias(SplitAddress(ParentAddress(row.Address)).Category, SplitAddress(ParentAddress(row.Address)).Name);
        held.TryGetValue(row.Address, out var entry);
        return new(row.Address, category, persistent, row.Context, ControlType(row, root), row.Value, row.Writable, row.Expandable,
            entry is not null, entry is null ? null : Raw(entry.Value), Empty(translated), Empty(field));
    }

    private static string? Empty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private ControlVariableRow MissingControlRow(Held entry)
    {
        Root? root = FindRoot(ParentAddress(entry.Row.Address));
        VariableRow row = entry.Row with { Value = Raw(entry.Value), Writable = false, Expandable = false,
            Type = entry.Row.Type.Length == 0 ? entry.Value.Type.ToString() : entry.Row.Type };
        var split = SplitAddress(ParentAddress(row.Address));
        string category = split.Category switch
        {
            VarCategory.Status => "status", VarCategory.Global => "global", VarCategory.Local => "local", VarCategory.Auto => "auto",
            VarCategory.System => "system", VarCategory.Frame => "frame", VarCategory.Table => "table", _ => "all"
        };
        return new(row.Address, category, Persistent(root) || split.Category == VarCategory.Status, row.Context, row.Type.ToLowerInvariant(), row.Value,
            false, false, true, row.Value, Empty(NameAlias(split.Category, split.Name)), null);
    }

    private static string ParentAddress(string address) => address.LastIndexOf('[') is var bracket && bracket > 0 ? address[..bracket] : address;

    private static string ControlType(VariableRow row, Root? root) => row.Expandable
        ? root?.Table is not null ? "table" : "array"
        : row.Type.ToLowerInvariant();

    private static bool Persistent(Root? root) => root?.Table?.IsStatus == true || root is not null && SplitAddress(root.Address).Category == VarCategory.Status;

    private static string ControlCategory(Root? root, Cell? cell)
    {
        if (root?.Table is not null) return "table";
        if (root is null) return SplitAddress(cell?.Row.Address ?? "").Category switch
        {
            VarCategory.Status => "status", VarCategory.Global => "global", VarCategory.Local => "local", VarCategory.Auto => "auto",
            VarCategory.System => "system", VarCategory.Frame => "frame", _ => "all"
        };
        return SplitAddress(root.Address).Category switch
        {
            VarCategory.Status => "status", VarCategory.Global => "global", VarCategory.Local => "local", VarCategory.Auto => "auto",
            VarCategory.System => "system", VarCategory.Frame => "frame", VarCategory.Table => "table",
            _ => "all"
        };
    }

    private bool Matches(ControlVariableRow row, ControlVariableQuery query)
    {
        if (!CategoryMatches(row, query.Category) || !TypeMatches(row, query.Type)) return false;
        bool name = query.Search.Length == 0 || row.Address.Contains(query.Search, StringComparison.OrdinalIgnoreCase) ||
            row.Context.Contains(query.Search, StringComparison.OrdinalIgnoreCase) || row.TranslatedName?.Contains(query.Search, StringComparison.OrdinalIgnoreCase) == true ||
            row.Field?.Contains(query.Search, StringComparison.OrdinalIgnoreCase) == true;
        bool value = query.Search.Length == 0 || ValueMatches(row, query.Search);
        return query.Match.ToLowerInvariant() switch
        {
            "name" => name, "value" => value, "both" => query.Search.Length == 0 || name || value, _ => false
        };
    }

    private static bool CategoryMatches(ControlVariableRow row, string category) => category.Equals("all", StringComparison.OrdinalIgnoreCase) ||
        category.Equals("persistent", StringComparison.OrdinalIgnoreCase) && row.Persistent ||
        category.Equals(row.Category, StringComparison.OrdinalIgnoreCase) || category.Equals("locked", StringComparison.OrdinalIgnoreCase) && row.Locked ||
        category.Equals("recent", StringComparison.OrdinalIgnoreCase) && row.Address.Length > 0;

    private static bool TypeMatches(ControlVariableRow row, string type)
    {
        if (type.Equals("all", StringComparison.OrdinalIgnoreCase)) return true;
        string normalized = type.ToLowerInvariant() switch { "int" => "integer", "bool" => "boolean", "str" => "string", _ => type.ToLowerInvariant() };
        return row.Type.Equals(normalized, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ValueMatches(ControlVariableRow row, string search)
    {
        if (row.Expandable) return false;
        if (NumericCondition.Parse(search) is { } condition)
            return row.Type is "integer" or "float" && TryNumber(row.Value, out double number) && condition.Matches(number);
        return row.Type switch
        {
            "boolean" => bool.TryParse(search, out bool expected) && bool.TryParse(row.Value, out bool actual) && expected == actual,
            "string" => row.Value.Contains(search, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool TryNumber(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
