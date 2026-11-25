using System.Globalization;
using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Player.Diagnostics;

internal enum BatchOperation { Set, Add, Subtract, Multiply, Invert, Lock, Unlock, ToggleLock }
internal sealed record BatchInput(BatchOperation Operation, string? Value = null, bool AlsoLock = false, bool AllColumns = false, string? RequiredType = null);
internal sealed record BatchLine(string Address, string Current, string New);
internal sealed record BatchResult(int Total, int Changed, int Unchanged, int Skipped, string Targets, BatchLine[] Lines, bool Limited, string Summary);
internal sealed class SelectionSummary
{
    // Index zero counts read-only scalars, the remaining indices are VarType.
    internal readonly int[] Types = new int[7];
    internal int Locked, Total;
    internal bool AllLocked => Locked > 0 && Locked == Total - Types[(int)VarType.Array] - Types[(int)VarType.Table];
    internal string? CommonType
    {
        get
        {
            int kind = 0; for (int i = 1; i <= 4; i++) if (Types[i] > 0) { if (kind != 0) return null; kind = i; }
            return kind == 0 ? null : ((VarType)kind).ToString();
        }
    }
    internal string Description(ConsoleLocale ui) => string.Join(" · ", new[] { 1, 2, 3, 4, 5, 6, 0 }.Where(i => Types[i] != 0)
        .Select(i => ui[i == 0 ? UiText.VarReadOnly : i == 6 ? UiText.VarTable : VariableLabels.Types[i]] + " " + Types[i].ToString(CultureInfo.InvariantCulture)));
}

internal sealed partial class VariableInspector
{
    private readonly record struct Target(string Address, Cell? Cell);

    private BrowserSelection ForOperation(BrowserSelection selection, out Root? parent)
    {
        var q = selection.Rows.Query; parent = q.Parent is { } path ? FindRoot(path) : null;
        if (!selection.Chosen.IsAll || q.Parent is not null && parent is not { IsArray: true } and not { Table: not null }) return selection;
        // All is query-relative. Re-evaluate even value predicates at this safe point, independently
        // of the display plan. Explicit selections instead denote the original addresses/flat indices.
        return selection.Remap(BuildPlan(q, parent, Environment.TickCount64).Map());
    }
    private IEnumerable<Target> Targets(BrowserSelection s, Root? parent, bool allColumns)
    {
        var map = s.Rows; int width = map.Grid && allColumns ? map.Width : 1;
        int available = parent is { IsArray: true } or { Table: not null } ? Elements(parent) : 0;
        foreach (var row in s.Chosen.Indices(map.Total))
        {
            if (map.Query.Parent is null) { var a = map.Addresses[row]; yield return new(a, TryCell(a)); continue; }
            for (int c = 0; c < width; c++)
            {
                int flat = map.Flat(row, allColumns ? c : s.Column);
                if (flat < available)
                {
                    var cell = Element(parent!, Coordinates(parent!, flat)); yield return new(cell.Row.Address, cell);
                }
                else
                {
                    int n = flat; var coordinates = new int[map.Shape.Length];
                    for (int i = coordinates.Length - 1; i >= 0; i--) { coordinates[i] = n % map.Shape[i]; n /= map.Shape[i]; }
                    yield return new(map.Query.Parent + "[" + string.Join(',', coordinates) + "]", null);
                }
            }
        }
    }
    private SelectionSummary Summarize(BrowserSelection s, Root? parent, bool allColumns)
    {
        int count = s.Count * (allColumns && s.Rows.Grid ? s.Rows.Width : 1); var result = new SelectionSummary { Total = count };
        if (parent is not null && count > 0 && (parent.IsArray || parent.Table is not null && s.Rows.Grid))
        {
            // Uniform arrays and grid columns can be counted without enumerating the selection.
            if (parent.Table is { } table)
            {
                for (int c = 0; c < table.Fields.Count; c++) if (allColumns || c == s.Column) result.Types[(int)VariableLabels.Kind(table.Fields[c].Type.ToString())] += s.Count;
            }
            else result.Types[parent.Ref!.CanWrite ? (int)VariableLabels.Kind((parent.Ref.Variable?.Type ?? OperandType.Boolean).ToString()) : 0] = count;
            if (held.Count != 0)
            {
                string prefix = parent.Address + "[";
                foreach (string key in held.Keys)
                {
                    if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    int flat = FlatIndex(key.AsSpan(prefix.Length, key.Length - prefix.Length - 1), s.Rows.Shape);
                    if (flat >= 0 && s.Chosen.Has(s.Rows.FindFlat(flat)) && (!s.Rows.Grid || allColumns || flat % s.Rows.Width == s.Column)) result.Locked++;
                }
            }
            return result;
        }
        foreach (var t in Targets(s, parent, allColumns))
        {
            var row = t.Cell?.Row; result.Types[row is null || !row.Writable && !row.Expandable ? 0 : (int)VariableLabels.Kind(row.Type)]++;
            if (held.ContainsKey(t.Address)) result.Locked++;
        }
        return result;
    }
    private static int FlatIndex(ReadOnlySpan<char> indices, int[] shape)
    {
        int dim = 0, flat = 0;
        foreach (var r in indices.Split(','))
        {
            if (dim == shape.Length || !int.TryParse(indices[r], NumberStyles.None, CultureInfo.InvariantCulture, out int n) || (uint)n >= shape[dim]) return -1;
            flat = flat * shape[dim++] + n;
        }
        return dim == shape.Length ? flat : -1;
    }

    internal BatchResult Batch(BrowserSelection selection, BatchInput input, bool execute = false, Action<string>? audit = null)
    {
        var s = ForOperation(selection, out var parent); int total = checked(s.Count * (s.Rows.Grid && input.AllColumns ? s.Rows.Width : 1));
        string targets = s.Chosen.IsAll ? ui.Format(UiText.BatchAll, total) : ui.Format(UiText.BatchTargets, total, Summarize(s, parent, input.AllColumns).Description(ui));
        if (total > ElementBudget) return new(total, 0, 0, 0, targets, [], true, ui[UiText.BatchLimit]);
        if (input.Operation == BatchOperation.ToggleLock) input = input with { Operation = Summarize(s, parent, false).AllLocked ? BatchOperation.Unlock : BatchOperation.Lock };
        List<BatchLine> lines = []; int changed = 0, unchanged = 0, skipped = 0, lineLimit = total > 200 ? 199 : 200;
        List<Change>? history = execute ? new(total) : null;
        foreach (var (address, cell) in Targets(s, parent, input.AllColumns))
        {
            held.TryGetValue(address, out var entry);
            var before = cell?.Reference is { } reference ? new CellState(reference.Value, entry?.Value) : new(entry?.Value ?? LmValue.Empty, entry?.Value);
            var value = before.Value; UiText? skip = null; bool altering = false;
            if (input.Operation == BatchOperation.Unlock && entry is not null)
            { altering = true; if (execute) ReleaseCell(address); }
            else if (cell is null) skip = UiText.BatchMissing;
            else if (cell.Row.Expandable) skip = UiText.BatchContainer;
            else if (!cell.Row.Writable) skip = UiText.BatchReadOnly;
            else if (input.Operation == BatchOperation.Unlock || input.Operation == BatchOperation.Lock && entry is not null) { /* already in requested state */ }
            else if (input.RequiredType is { } required && cell.Row.Type != required) skip = UiText.BatchWrongType;
            else
            {
                skip = Calculate(before.Value, input, out value);
                if (skip is null && TooLong(cell, value)) skip = UiText.BatchLength;
                if (skip is null)
                {
                    altering = input.Operation == BatchOperation.Lock || value != before.Value;
                    if (execute)
                    {
                        if (value != before.Value) WriteCell(cell, value);
                        value = cell.Reference!.Value;
                        if (input.Operation == BatchOperation.Lock || input.AlsoLock) HoldCell(cell, value);
                    }
                }
            }
            if (skip is not null) skipped++; else if (altering) changed++; else unchanged++;
            if (execute && skip is null)
            {
                var after = new CellState(value, held.GetValueOrDefault(address)?.Value);
                if (before != after) history!.Add(new(address, before, after));
            }
            if (!execute && lines.Count < lineLimit) lines.Add(new(address, VariableLabels.SingleLine(cell?.Row.Value ?? ""),
                skip is { } why ? ui[why] : altering ? VariableLabels.SingleLine(Raw(value)) : ui[UiText.BatchUnchanged]));
        }
        if (!execute && total > lineLimit) lines.Add(new(ui.Format(UiText.BatchMore, total - lineLimit), "", ""));
        string message = !execute ? ui.Format(UiText.BatchPreview, changed, unchanged, skipped) : input.Operation is BatchOperation.Lock or BatchOperation.Unlock ?
            ui.Format(input.Operation == BatchOperation.Lock ? UiText.BatchLocked : UiText.BatchUnlocked, changed) + (skipped > 0 ? ui.Format(UiText.BatchSkipped, skipped) : "") : ui.Format(UiText.BatchDone, changed, skipped);
        if (history is not null)
        {
            Remember(history); audit?.Invoke(message);
            foreach (var c in history.Take(20)) audit?.Invoke($"{c.Address}: {LogValue(c.Before.Value)} → {LogValue(c.After.Value)}");
            if (history.Count > 20) audit?.Invoke(ui.Format(UiText.BatchMore, history.Count - 20));
        }
        return new(total, changed, unchanged, skipped, targets, [.. lines], false, message);
    }
    private static string LogValue(LmValue value) => Audit(new("", "", value.Type.ToString(), Raw(value), false, false, 0));
    private static UiText? Calculate(LmValue old, BatchInput input, out LmValue result)
    {
        result = old; var op = input.Operation; var text = input.Value ?? "";
        if (op == BatchOperation.Lock && input.Value is null) return null;
        if (op is BatchOperation.Set or BatchOperation.Lock)
        {
            if (TryValue(old.Type, text) is { } parsed) { result = parsed; return null; }
            return old.Type == OperandType.Integer && double.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? UiText.BatchOverflow : UiText.BatchInvalid;
        }
        if (op == BatchOperation.Invert)
        { if (old.Type != OperandType.Boolean) return UiText.BatchWrongType; result = !old.AsBool(); return null; }
        if (old.Type is not (OperandType.Integer or OperandType.Float)) return UiText.BatchWrongType;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double operand) || !double.IsFinite(operand)) return UiText.BatchInvalid;
        if (old.Type == OperandType.Integer && op != BatchOperation.Multiply && operand != Math.Truncate(operand)) return UiText.BatchInvalid;
        double n = op switch { BatchOperation.Add => old.AsFloat() + operand, BatchOperation.Subtract => old.AsFloat() - operand, _ => old.AsFloat() * operand };
        if (old.Type == OperandType.Integer)
        { n = Math.Round(n, MidpointRounding.AwayFromZero); if (n is < int.MinValue or > int.MaxValue) return UiText.BatchOverflow; result = (int)n; }
        else { if (!double.IsFinite(n)) return UiText.BatchOverflow; result = n; }
        return null;
    }
    internal string CopySelection(BrowserSelection selection, int format)
    {
        var s = ForOperation(selection, out var parent); var text = new StringBuilder(); bool first = true, single = s.Count == 1;
        foreach (var t in Targets(s, parent, false))
        {
            var row = t.Cell?.Row ?? held.GetValueOrDefault(t.Address)?.Row; if (row is null) continue;
            if (!first) text.Append("\r\n"); first = false;
            text.Append(format switch { 4 => SplitAddress(t.Address).Name, 5 => single ? row.Value : row.Value.ReplaceLineEndings("↵"), 6 => t.Address, _ => SetCommand(t.Address, row.Value) });
        }
        return text.ToString();
        static string SetCommand(string address, string value)
        {
            var prefix = "set " + Quote(address) + " ";
            if (value.ReplaceLineEndings("") == value) return prefix + Quote(value);
            // An actual line break would split a copied command. JSON escaping is opt-in, so
            // existing commands such as set Path "C:\new" still take the exact original literal.
            var json = System.Text.Json.JsonEncodedText.Encode(value, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
            return prefix + Quote(json.ToString()) + " --escaped";
        }
        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
