using System.Globalization;
using System.Runtime.CompilerServices;
using LiveMaker.Core.Db;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Detached, displayable data. No VM object, setter, or array is sent to a UI thread.</summary>
public sealed record VariableRow(string Address, string Context, string Type, string Value, bool Writable, bool Expandable, long Identity)
{
    public override string ToString() => $"{(Expandable ? "+ " : "")}{Address}  ·  {Type}  =  {Value}" + (Context.Length == 0 ? "" : $"  ({Context})");
}
public sealed record VariableQuery(string Search = "", string? Parent = null, int Offset = 0);
public sealed record VariablePage(VariableRow[] Rows, int Total, int Offset)
{
    public const int Size = 80;
    public string Range => Total == 0 ? "0 / 0" : $"{Offset + 1}–{Offset + Rows.Length} / {Total}";
}

/// <summary>Short-lived references reconstructed at each game-thread safe point. Never evaluates user code.</summary>
internal sealed partial class VariableInspector(LmVm vm, ConsoleLocale ui)
{
    private sealed record Identity(long Number);
    private readonly ConditionalWeakTable<object, Identity> identities = new();
    private long nextIdentity;
    private long Id(object owner) => identities.TryGetValue(owner, out var id) ? id.Number : identities.GetValue(owner, _ => new(++nextIdentity)).Number;

    private sealed record Root(string Address, string Context, ValueReference? Ref = null, MemoryTable? Table = null, bool KeyArray = false)
    {
        public bool IsArray => Ref?.Variable?.IsArray == true || KeyArray;
        public IReadOnlyList<int> Shape => KeyArray ? KeyShape : Ref!.Variable!.Dimensions;
        private static readonly int[] KeyShape = [258]; // includes VM wheel-down/up virtual keys 256, 257
    }

    private Root Declared(VariableEntry entry) => new(entry.Scope switch
    {
        VariableScope.AutoDestroy => $"auto:{entry.OwnerDepth}:", VariableScope.Local => $"local:{entry.OwnerDepth}:",
        VariableScope.Status => "status:", _ => "global:"
    } + entry.Name, entry.OwnerDepth < 0 ? "" : vm.FrameScript(entry.OwnerDepth) ?? "", ValueReference.For(entry.Variable));

    private Root? SystemRoot(string name) => vm.InspectSystemVariable(name) is { } reference
        ? new("system:" + name, "", reference, KeyArray: name.ToUpperInvariant() is "@KEYPUSH" or "@KEYREPEAT" or "@KEYCLICK") : null;
    private static Root TableRoot(MemoryTable table) => new("table:" + table.Name, table.IsStatus ? "STATUS table" : "table", Table: table);
    private IEnumerable<Root> Frames() => vm.InspectFrames().Select(v => new Root($"frame:{v.Depth}:{v.Name}", v.Script, v.Reference));

    private IEnumerable<Root> Roots()
    {
        foreach (var entry in vm.Expressions.Variables.Entries) yield return Declared(entry);
        foreach (var root in Frames()) yield return root;
        foreach (var name in vm.SystemVariableNames) if (SystemRoot(name) is { } root) yield return root;
        foreach (var table in vm.Expressions.Database.Tables) yield return TableRoot(table);
    }

    private Root? FindRoot(string address)
    {
        if (address.StartsWith('@')) return SystemRoot(address);
        if (address.StartsWith("system:", StringComparison.OrdinalIgnoreCase)) return SystemRoot(address[7..]);
        if (address.StartsWith("frame:", StringComparison.OrdinalIgnoreCase)) return Frames().FirstOrDefault(r => r.Address.Equals(address, StringComparison.OrdinalIgnoreCase));
        if (address.StartsWith("table:", StringComparison.OrdinalIgnoreCase)) return vm.Expressions.Database.Find(address[6..]) is { } table ? TableRoot(table) : null;
        if (vm.Expressions.Variables.Find(address) is { } visible) return Declared(visible);
        var (category, name, depth) = SplitAddress(address);
        VariableScope? scope = category switch { VarCategory.Global => VariableScope.Global, VarCategory.Status => VariableScope.Status,
            VarCategory.Local => VariableScope.Local, VarCategory.Auto => VariableScope.AutoDestroy, _ => null };
        if (scope is null) return null;
        bool Matches(VariableEntry e) => e.Scope == scope && e.OwnerDepth == depth && name.Equals(e.Name, StringComparison.OrdinalIgnoreCase);
        var entry = vm.Expressions.Variables.Find(name);
        if (entry is null && scope != VariableScope.Local) return null;
        if (entry is null || !Matches(entry)) entry = vm.Expressions.Variables.Entries.LastOrDefault(Matches);
        return entry is null ? null : Declared(entry);
    }

    private sealed record Cell(VariableRow Row, ValueReference? Reference = null, DatabaseField? Field = null, int[]? Indices = null);
    private Cell RootCell(Root root)
    {
        if (root.Table is { } table) return new(new(root.Address, root.Context, "Table", $"{table.Records.Count} × {table.Fields.Count}", false, true, Id(table)));
        var reference = root.Ref!;
        if (root.IsArray) return new(new(root.Address, root.Context, (reference.Variable?.Type ?? OperandType.Boolean) + "[]",
            "[" + string.Join(',', root.Shape) + "]", false, true, Id((object?)reference.Variable ?? vm)));
        return Scalar(root.Address, root.Context, reference, (object?)reference.Variable ?? vm);
    }

    private Cell Scalar(string address, string context, ValueReference reference, object owner, DatabaseField? field = null)
    {
        var value = reference.Value;
        string text = value.Type == OperandType.Float ? value.AsFloat().ToString("R", CultureInfo.InvariantCulture) : value.AsString();
        return new(new(address, context, value.Type.ToString(), text, reference.CanWrite, false, Id(owner)), reference, field);
    }

    private Cell Element(Root root, int[] indices)
    {
        string address = root.Address + "[" + string.Join(',', indices) + "]";
        if (root.Table is { } table)
        {
            if (indices is not [var row, var col] || (uint)row >= table.Records.Count || (uint)col >= table.Fields.Count)
                throw new FormatException(ui[UiText.Bounds]);
            var field = table.Fields[col]; var record = table.Records[row];
            return Scalar(address, field.Name, new(() => record[col], v => table.Set(field.Name, v, vm.Expressions.Bytes, row)), record, field);
        }
        if (!root.IsArray || indices.Length != root.Shape.Count || indices.Where((index, i) => (uint)index >= root.Shape[i]).Any())
            throw new FormatException(ui[UiText.Rank]);
        return Scalar(address, root.Context, root.Ref!.Element(indices), (object?)root.Ref.Variable ?? vm) with { Indices = indices };
    }

    private Cell Resolve(string address)
    {
        if (FindRoot(address) is { } whole) return RootCell(whole);
        int bracket = address.LastIndexOf('[');
        if (bracket > 0 && address.EndsWith(']') && FindRoot(address[..bracket]) is { } root)
        {
            int[] indices = address[(bracket + 1)..^1].Split(',').Select(s => int.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                ? n : throw new FormatException(ui[UiText.Indices])).ToArray();
            return Element(root, indices);
        }
        throw new FormatException(ui.Format(UiText.UnknownVariable, address));
    }

    public VariableRow Get(string address) => Resolve(address).Row;

    public VariablePage Inspect(VariableQuery query)
    {
        bool Matches(string value) => value.Contains(query.Search, StringComparison.OrdinalIgnoreCase);
        if (query.Parent is null)
        {
            var roots = Roots().Where(r => Matches(r.Address)).OrderBy(r => r.Address, StringComparer.OrdinalIgnoreCase).ToArray();
            return Page(roots.Length, i => RootCell(roots[i]).Row);
        }
        var root = FindRoot(query.Parent) ?? throw new FormatException(ui.Format(UiText.Gone, query.Parent));
        if (root.Table is { } table)
        {
            int[] columns = Enumerable.Range(0, table.Fields.Count).Where(col => Matches(table.Fields[col].Name) || Matches(root.Address)).ToArray();
            return Page(checked(table.Records.Count * columns.Length), i => Element(root, [i / columns.Length, columns[i % columns.Length]]).Row);
        }
        if (!root.IsArray) throw new FormatException(ui[UiText.SelectArray]);
        // Calculate only the visible slice, even for a million-element array.
        return Page(root.KeyArray ? 258 : root.Ref!.Variable!.Count, flat =>
        {
            int[] indices = new int[root.Shape.Count];
            for (int i = indices.Length - 1; i >= 0; i--) { indices[i] = flat % root.Shape[i]; flat /= root.Shape[i]; }
            return Element(root, indices).Row;
        });

        VariablePage Page(int count, Func<int, VariableRow> row)
        {
            int offset = query.Offset >= count ? Math.Max(0, (count - 1) / VariablePage.Size * VariablePage.Size) : Math.Max(0, query.Offset);
            return new(Enumerable.Range(offset, Math.Min(count - offset, VariablePage.Size)).Select(row).ToArray(), count, offset);
        }
    }

    public string Set(string address, string text, VariableRow? expected = null)
    {
        var cell = Resolve(address); var row = cell.Row;
        CheckDraft(row, expected);
        if (!row.Writable) throw new FormatException(ui[row.Expandable ? UiText.SelectElement : UiText.ReadOnly]);
        var before = State(cell); var value = Parse(before.Value.Type, text);
        if (TooLong(cell, value) && cell.Field is { } field)
            throw new FormatException(ui.Format(UiText.FieldLimit, field.ByteLength));
        WriteCell(cell, value); var after = row with { Value = Raw(cell.Reference!.Value) };
        Remember([new(row.Address, before, State(cell))]);
        if (tracking) { Observe(row.Address, row.Value); Observe(row.Address, text); Observe(row.Address, after.Value); }
        return $"{row.Address}: {Audit(row)} → {Audit(after)}";
    }

    private bool TooLong(Cell cell, LmValue value) => cell.Field is { Type: OperandType.String } f && vm.Expressions.Bytes.Length(value.AsString()) > f.ByteLength;
    private void WriteCell(Cell cell, LmValue value)
    {
        var reference = cell.Reference!;
        if (held.TryGetValue(cell.Row.Address, out var existing))
        {
            existing.Detach();
            reference.Set(value);
            existing.Value = reference.Value;
            Bind(existing, cell);
        }
        else reference.Set(value);
    }

    private void CheckDraft(VariableRow row, VariableRow? expected)
    {
        // A re-declaration at the same address can accept the draft when it still means the same
        // thing. Keep the check on the game thread: another frame may elapse after the UI submits.
        if (expected is not null && (!row.Address.Equals(expected.Address, StringComparison.OrdinalIgnoreCase) || expected.Type != row.Type || expected.Context != row.Context))
            throw new FormatException(ui[UiText.Changed]);
    }

    // An empty or multiline string must still produce one unambiguous edit record in the console/file.
    private static string Audit(VariableRow row) => row.Type != nameof(OperandType.String) ? row.Value : "\"" + row.Value
        .Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).ReplaceLineEndings("\\n")
        .Replace("\0", "\\0", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal) + "\"";

    private LmValue Parse(OperandType type, string text) => TryValue(type, text) ?? throw new FormatException(ui.Format(UiText.InvalidValue, $"{type}: {text}"));
    private static LmValue? TryValue(OperandType type, string text) => type switch
    {
        OperandType.String => LmValue.From(text),
        OperandType.Integer when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) => LmValue.From(n),
        OperandType.Float when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) => LmValue.From(n),
        OperandType.Boolean when bool.TryParse(text, out bool b) => LmValue.From(b),
        OperandType.Boolean when text is "1" or "0" => LmValue.From(text == "1"),
        _ => (LmValue?)null
    };
}
