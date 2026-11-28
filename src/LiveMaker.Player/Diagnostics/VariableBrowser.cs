using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using System.Globalization;

namespace LiveMaker.Player.Diagnostics;

internal enum VarCategory { All, Global, Status, Local, Auto, System, Frame, Table, Locked, Recent }
internal enum VarMatch { Both, Name, Value }
internal enum VarText { Current, Original, Translation, Both }
internal enum VarType { All, Integer, Float, Boolean, String, Array, Table }
internal enum VarColumn { Default, Name, Category, Type, Value, Parallel, Locked, Location, Index, Field, Grid, TranslatedName, Snapshot }
internal enum VarCompare { All, Changed, Unchanged, Increased, Decreased }
internal sealed record BrowserQuery(VarCategory Category = VarCategory.All, string Search = "", VarMatch Match = VarMatch.Both,
    VarText Text = VarText.Both, VarType Type = VarType.All, string? Parent = null, bool? Grid = null,
    VarColumn Sort = VarColumn.Default, bool Descending = false, int SortCell = 0, VarCompare Compare = VarCompare.All)
{
    internal bool Filtered => Search.Length != 0 || Type != VarType.All || Compare != VarCompare.All;
    internal BrowserQuery DefaultOrder() => this with { Sort = VarColumn.Default, Descending = false, SortCell = 0 };
}
internal sealed record BrowserPosition(BrowserQuery Query, int Top = 0, string? Address = null, int Column = 0,
    BrowserSelection? Selection = null, int Horizontal = 0);
internal sealed class VariableNavigation
{
    private readonly Stack<BrowserPosition> parents = new();
    public int Depth => parents.Count;
    public IEnumerable<BrowserPosition> Ancestors => parents.Reverse();
    public void Enter(BrowserPosition parent) => parents.Push(parent);
    public BrowserPosition? Back() => parents.TryPop(out var parent) ? parent : null;
    public BrowserPosition? BackTo(int level)
    {
        if ((uint)level >= parents.Count) return null;
        while (parents.Count > level + 1) parents.Pop();
        return parents.Pop();
    }
    public void Clear() => parents.Clear();
}
internal sealed record BrowserRequest(BrowserQuery Query, int Offset, int Count, bool Rebuild = false, string? Locate = null,
    BrowserSelection? Selection = null);
internal sealed record BrowserItem(VariableRow Row, string Name, VarCategory Category, string Type, string Display, string Position,
    string? Original, string? Translation, int Locks, long Changed, string Field, string Index, bool Missing, bool FrameRestore, string TranslatedName = "",
    int ElementCount = 0, LmValue? Snapshot = null);
internal sealed record BrowserLine(string Index, BrowserItem?[] Cells);
internal sealed record CategoryCount(int Matches, int Total);
internal sealed record BrowserSlice(int Offset, int Total, BrowserLine[] Lines, CategoryCount[] Counts, int Located, BrowserItem? Selection,
    string[] Options, BrowserItem? Parent, string[] GridHeaders, bool CanGrid, bool Grid, bool Table, bool Matrix,
    bool Limited, bool RecentLimited, bool HasTranslations, int IndexProgress, string? IndexError, long Version,
    BrowserRows Rows, BrowserSelection? Mapped, SelectionSummary? Summary, bool MissingParent, bool CanUndo, bool CanRedo, bool HasTranslatedNames = false,
    SnapshotInfo? Snapshot = null);

internal static class VariableLabels
{
    internal static readonly UiText[] Categories = [UiText.VarAll, UiText.VarGlobal, UiText.VarPersistent, UiText.VarLocal, UiText.VarAuto, UiText.VarSystem, UiText.VarFrame, UiText.VarTables, UiText.VarLocked, UiText.VarRecent];
    internal static readonly UiText[] Types = [UiText.VarAll, UiText.VarInteger, UiText.VarFloat, UiText.VarBoolean, UiText.VarString, UiText.VarArray, UiText.VarTables];
    internal static string Category(ConsoleLocale ui, VarCategory category) => ui[Categories[(int)category]];
    internal static VarType Kind(string type) => type.EndsWith("[]", StringComparison.Ordinal) ? VarType.Array : type switch
    { "Integer" => VarType.Integer, "Float" => VarType.Float, "Boolean" => VarType.Boolean, "String" => VarType.String, "Table" => VarType.Table, _ => VarType.All };
    internal static string ScalarType(ConsoleLocale ui, string type) => ui[Types[(int)Kind(type)]];
    internal static string SingleLine(string value)
    {
        string text = value.ReplaceLineEndings("↵");
        return text.Length <= 300 ? text : text[..(char.IsHighSurrogate(text[299]) ? 299 : 300)] + "…";
    }
}

internal sealed partial class VariableInspector
{
    internal const int ElementBudget = 200_000;
    private static (VarCategory Category, string Name, int Depth) SplitAddress(string address)
    {
        int colon = address.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0) return (VarCategory.All, address, -1);
        var category = address[..colon].ToLowerInvariant() switch { "global" => VarCategory.Global, "status" => VarCategory.Status,
            "local" => VarCategory.Local, "auto" => VarCategory.Auto, "system" => VarCategory.System, "frame" => VarCategory.Frame, "table" => VarCategory.Table, _ => VarCategory.All };
        var name = address[(colon + 1)..]; int depth = -1;
        if (category is VarCategory.Auto or VarCategory.Frame or VarCategory.Local && name.IndexOf(':', StringComparison.Ordinal) is var next && next >= 0 &&
            int.TryParse(name.AsSpan(0, next), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) { depth = parsed; name = name[(next + 1)..]; }
        return (category, name, depth);
    }
    private static int Elements(Root root) => root.Table is { } t ? checked(t.Records.Count * t.Fields.Count) : root.KeyArray ? 258 : root.IsArray ? root.Ref!.Variable!.Count : 0;
    private static int[] Shape(Root root) => root.Table is { } t ? [t.Records.Count, t.Fields.Count] : root.IsArray ? root.Shape.ToArray() : [];
    private static int[] Coordinates(Root root, int flat)
    {
        if (root.Table is { } t) return [flat / t.Fields.Count, flat % t.Fields.Count];
        var shape = root.Shape; var indices = new int[shape.Count];
        for (int i = indices.Length - 1; i >= 0; i--) { indices[i] = flat % shape[i]; flat /= shape[i]; }
        return indices;
    }
    private static LmValue ReadValue(Root root, int flat) => root.Table is { } t ? t.Records[flat / t.Fields.Count][flat % t.Fields.Count] :
        flat < 0 ? root.Ref!.Value : root.KeyArray ? root.Ref!.Element([flat]).Value : root.Ref!.Variable!.Get(flat);
    internal static string Raw(LmValue value) => value.Type == OperandType.Float ? value.AsFloat().ToString("R", CultureInfo.InvariantCulture) : value.AsString();
    private static string Subscript(Root root, int flat) => "[" + string.Join(',', Coordinates(root, flat)) + "]";

    private string NameAlias(VarCategory category, string name, string? field = null) => (category switch
    {
        VarCategory.Table when field is not null => Package?.Variables?.Find(VariableNameKind.Field, name, field),
        VarCategory.Table => Package?.Variables?.Find(VariableNameKind.Table, null, name),
        VarCategory.Global or VarCategory.Local or VarCategory.Auto or VarCategory.Status => Package?.Variables?.Find(VariableNameKind.Variable, null, name),
        _ => null
    }) ?? "";

    private BrowserItem Describe(Root? root, VariableRow row, string index, long now, VarCategory view)
    {
        var (category, name, depth) = SplitAddress(row.Address);
        string? field = category == VarCategory.Table && index.Length != 0 ? row.Context : null;
        string alias = NameAlias(category, index.Length == 0 ? name : name[..^index.Length], field);
        if (depth >= 0 && category is VarCategory.Frame or VarCategory.Local) name += ui.Format(UiText.VarDepth, depth);
        string type = VariableLabels.ScalarType(ui, row.Type), display = VariableLabels.SingleLine(row.Value);
        if (row.Expandable && root is not null)
        {
            if (root.Table is { } t)
            {
                type = ui[UiText.VarTable] + $" {t.Records.Count}×{t.Fields.Count}";
                display = string.Format(CultureInfo.InvariantCulture, ui[UiText.VarTableSize], t.Records.Count, t.Fields.Count) + " ›";
            }
            else { type = VariableLabels.ScalarType(ui, row.Type[..^2]) + "[" + string.Join('×', root.Shape) + "]"; display = Preview(root) + " ›"; }
        }
        string? original = null, translation = null;
        if (row.Type == "String" && textIndex is not null) (original, translation) = textIndex.Counterpart(row.Value);
        held.TryGetValue(row.Address, out var entry);
        int locks = entry is not null ? 1 : row.Expandable ? held.Keys.Count(a => a.StartsWith(row.Address + "[", StringComparison.OrdinalIgnoreCase)) : 0;
        long time = recent.GetValueOrDefault(row.Address, -1);
        string position = view == VarCategory.Locked && entry is not null ? LockStatus(entry) : view == VarCategory.Recent && time >= 0 ? ui.Format(UiText.VarAge, Math.Max(0, now - time) / 1000) :
            category is VarCategory.Frame or VarCategory.Local or VarCategory.Auto ? row.Context : "";
        return new(row, name, category, type, display, position, original, translation, locks, time,
            field ?? "", index, entry?.Missing == true, entry is { Missing: false, Owner: null }, alias,
            row.Expandable && root is not null ? Elements(root) : 0, row.Expandable ? null : SnapshotValue(row.Address, index));
    }

    private static string Preview(Root root)
    {
        int count = Elements(root), width = root.Shape.Count == 2 ? root.Shape[1] : 0;
        var values = Enumerable.Range(0, Math.Min(count, 8)).Select(i => VariableLabels.SingleLine(Raw(ReadValue(root, i)))).ToArray();
        if (width > 0)
        {
            var groups = values.Chunk(width).Select(c => "[" + string.Join(',', c) + (count > 8 && c.Length < width ? ",…" : "") + "]");
            return "[" + string.Join(", ", groups) + (count > 8 ? ", …" : "") + "]";
        }
        return "[" + string.Join(", ", values) + (count > 8 ? ", …" : "") + "]";
    }
}
