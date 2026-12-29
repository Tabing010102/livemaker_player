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
        return ControlRow(cell, FindRoot(address[..(address.LastIndexOf('[') is var bracket && bracket > 0 ? bracket : address.Length)]));
    }

    internal ControlVariablePage ControlFind(ControlVariableQuery query)
    {
        if (query.Offset < 0) throw new FormatException(ui[UiText.Offset]);
        if (query.Limit is < 1 or > 500) throw new FormatException("Limit must be between 1 and 500.");
        Root? parent = query.Parent is null ? null : FindRoot(query.Parent);
        if (query.Parent is not null && parent is null) throw new FormatException(ui.Format(UiText.Gone, query.Parent));
        if (parent is { } parentRoot && !parentRoot.IsArray && parentRoot.Table is null) throw new FormatException(ui[UiText.SelectArray]);

        var roots = Roots().DistinctBy(r => r.Address, StringComparer.OrdinalIgnoreCase).ToArray();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["all"] = roots.Length, ["global"] = 0, ["status"] = 0, ["local"] = 0, ["auto"] = 0,
            ["system"] = 0, ["frame"] = 0, ["table"] = 0, ["locked"] = held.Count, ["recent"] = recent.Count
        };
        foreach (var root in roots)
        {
            string category = ControlCategory(root, null);
            if (counts.ContainsKey(category)) counts[category]++;
        }

        var rows = new List<ControlVariableRow>();
        int budget = ElementBudget;
        bool limited = false;
        if (parent is { } selectedParent)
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
            if (query.Category.Equals("locked", StringComparison.OrdinalIgnoreCase) || query.Category.Equals("recent", StringComparison.OrdinalIgnoreCase))
            {
                rows.Clear();
                IEnumerable<string> addresses = query.Category.Equals("locked", StringComparison.OrdinalIgnoreCase) ? held.Keys : recent.Keys;
                foreach (string address in addresses)
                    if (TryCell(address) is { } cell)
                    {
                        ControlVariableRow special = ControlRow(cell, FindRoot(address[..(address.LastIndexOf('[') is var bracket && bracket > 0 ? bracket : address.Length)]));
                        if (Matches(special, query)) rows.Add(special);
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
            Root? root = FindRoot(entry.Row.Address[..(entry.Row.Address.LastIndexOf('[') is var bracket && bracket > 0 ? bracket : entry.Row.Address.Length)]);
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
            ? NameAlias(VarCategory.Table, table.Name, field) : NameAlias(SplitAddress(row.Address).Category, SplitAddress(row.Address).Name);
        held.TryGetValue(row.Address, out var entry);
        return new(row.Address, category, persistent, row.Context, ControlType(row, root), row.Value, row.Writable, row.Expandable,
            entry is not null, entry is null ? null : Raw(entry.Value), Empty(translated), Empty(field));
    }

    private static string? Empty(string? value) => string.IsNullOrEmpty(value) ? null : value;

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
            "name" => name, "value" => value, "both" => name && value, _ => false
        };
    }

    private static bool CategoryMatches(ControlVariableRow row, string category) => category.Equals("all", StringComparison.OrdinalIgnoreCase) ||
        category.Equals("persistent", StringComparison.OrdinalIgnoreCase) && row.Persistent ||
        category.Equals(row.Category, StringComparison.OrdinalIgnoreCase) || category.Equals("locked", StringComparison.OrdinalIgnoreCase) && row.Locked;

    private static bool TypeMatches(ControlVariableRow row, string type)
    {
        if (type.Equals("all", StringComparison.OrdinalIgnoreCase)) return true;
        string normalized = type.ToLowerInvariant() switch { "int" => "integer", "bool" => "boolean", "str" => "string", _ => type.ToLowerInvariant() };
        return row.Type.Equals(normalized, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ValueMatches(ControlVariableRow row, string search)
    {
        string value = row.Value;
        if (TryNumber(value, out double number))
        {
            if (search.StartsWith(">=", StringComparison.Ordinal) && double.TryParse(search[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out double min)) return number >= min;
            if (search.StartsWith("<=", StringComparison.Ordinal) && double.TryParse(search[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out double max)) return number <= max;
            if (search.StartsWith(">", StringComparison.Ordinal) && double.TryParse(search[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out min)) return number > min;
            if (search.StartsWith("<", StringComparison.Ordinal) && double.TryParse(search[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out max)) return number < max;
            int range = search.IndexOf("..", StringComparison.Ordinal);
            if (range > 0 && double.TryParse(search[..range], NumberStyles.Float, CultureInfo.InvariantCulture, out min) && double.TryParse(search[(range + 2)..], NumberStyles.Float, CultureInfo.InvariantCulture, out max))
                return number >= min && number <= max;
        }
        return value.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryNumber(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
