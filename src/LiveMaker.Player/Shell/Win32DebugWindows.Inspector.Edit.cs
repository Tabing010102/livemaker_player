using System.Globalization;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private string[] displayedOptions = [];
    private void BindEditor(BrowserItem? item, bool same)
    {
        bool wasFilling = filling; filling = true;
        if (!same) { dirty = false; editBase = null; }
        bound = item; bool can = item?.Row.Writable == true, locked = item is { Locks: > 0, Row.Expandable: false };
        bool pair = item?.Original is not null || item?.Translation is not null;
        EnableWindow(number, can); EnableWindow(multiline, can); EnableWindow(boolean, can); EnableWindow(apply, can);
        EnableWindow(hold, can || locked); EnableWindow(copy, item is not null); EnableWindow(recentValues, can && editorOptions.Length != 0);
        EnableWindow(original, can && pair); EnableWindow(translation, can && pair);
        SetWindowTextW(hold, Ui[locked ? UiText.VarUnlock : UiText.VarLock]);
        string value = item is { Row.Expandable: false } ? item.Row.Value : "";
        if (ActiveInput() == number && !displayedOptions.SequenceEqual(editorOptions) && SendMessageW(number, 0x157, 0, 0) == 0)
        {
            string draft = Text(number); Items(number, editorOptions, -1); displayedOptions = editorOptions;
            if (dirty) SetWindowTextW(number, draft);
        }
        if (!dirty)
        {
            var h = ActiveInput(); if (h == boolean) SendMessageW(boolean, ComboSelect, value == "TRUE" ? 0 : 1, 0);
            else if (Text(h) != (h == multiline ? value.ReplaceLineEndings("\r\n") : value)) SetWindowTextW(h, h == multiline ? value.ReplaceLineEndings("\r\n") : value);
            editBase = value;
        }
        string info = item is null ? "" : item.Row.Address + " · " + item.Type + " · " + (item.Category switch
        {
            VarCategory.Global => Ui[UiText.VarGlobalDetail], VarCategory.Status => Ui[UiText.VarStatusDetail], VarCategory.Auto => Ui[UiText.VarAutoDetail], VarCategory.Local => Ui[UiText.VarLocalDetail],
            VarCategory.System => Ui[UiText.VarSystemDetail], VarCategory.Table when item.Row.Context == "STATUS table" => Ui[UiText.VarStatusTable], _ => VariableLabels.Category(Ui, item.Category)
        });
        if (item is { Category: VarCategory.Local or VarCategory.Frame or VarCategory.Auto, Row.Context.Length: > 0 }) info += " · " + item.Row.Context;
        if (item?.Missing == true) info += " · " + Ui[UiText.VarMissing];
        else if (item is { Row.Expandable: true }) info += " · " + Ui[UiText.VarReadOnly] + " · " + Ui[item.Row.Type == "Table" ? UiText.VarTableReadOnly : UiText.VarArrayReadOnly] + " · " + Ui[UiText.VarExpandHint];
        else if (item is { Row.Writable: false }) info += " · " + Ui[UiText.VarReadOnly] + " · " + Ui[item.Category == VarCategory.Frame ? UiText.VarFrame : UiText.VarSystemReadOnly];
        if (item?.FrameRestore == true) info += " · " + Ui[UiText.VarFrameRestore] + " · " + Ui[UiText.VarRestoreHint];
        SetWindowTextW(detail, info); SetWindowTextW(gameValue, dirty && value != editBase ? Ui.Format(UiText.VarGameValue, VariableLabels.SingleLine(value)) : "");
        filling = wasFilling;
    }
    private string Draft() => bound?.Row.Type == "Boolean" ? SendMessageW(boolean, ComboSelection, 0, 0) == 0 ? "TRUE" : "FALSE" :
        !dirty && bound is not null ? bound.Row.Value : Text(ActiveInput());

    private void ApplyEdit()
    {
        if (bound is { Row.Writable: true } item) editing = commands.Set(item.Row, Draft());
    }
    private void ToggleHold()
    {
        if (bound is not { Row.Expandable: false } item) return;
        if (item.Locks > 0) editing = commands.Release(item.Row);
        else if (item.Row.Writable) editing = commands.Hold(item.Row, dirty ? Draft() : null);
    }
    private void Nudge(int delta, bool commit)
    {
        if (bound is not { Row.Type: "Integer", Row.Writable: true }) return;
        if (!int.TryParse(Text(number), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || (long)n + delta is < int.MinValue or > int.MaxValue)
        { resultSuccess = false; resultText = $"✗ {DateTime.Now:HH:mm:ss}  " + Ui.Format(UiText.InvalidValue, Text(number)); UpdateNotice(); return; }
        dirty = true; SetWindowTextW(number, (n + delta).ToString(CultureInfo.InvariantCulture)); if (commit) ApplyEdit();
    }
    private void FillValue(string s) { dirty = true; SetWindowTextW(multiline, s.ReplaceLineEndings("\r\n")); FocusEditor(); }
    private void EditorCommand(nint h, int code)
    {
        if (h == search && code == 0x300) { Navigate(browser with { Search = Text(search) }, delay: 250); return; }
        if ((h == match || h == textMode || h == typeMode) && code == 1)
        {
            int i = (int)SendMessageW(h, ComboSelection, 0, 0);
            if (i >= 0) Navigate(h == match ? browser with { Match = (VarMatch)i } : h == textMode ? browser with { Text = (VarText)i } : browser with { Type = (VarType)i }); return;
        }
        if (h == categories && code == 1)
        {
            int i = (int)SendMessageW(h, ListSelection, 0, 0);
            if (i is < 0 or 8) { SendMessageW(categories, ListSelect, CategoryIndex(browser.Category), 0); return; }
            navigation.Clear(); Navigate(browser with { Category = CategoryAt(i), Parent = null, Grid = null, Sort = VarColumn.Default, Descending = false }); return;
        }
        if (h == multiline && code == 0x300 || h == number && code is 5 or 1) { dirty = true; return; }
        if (h == boolean && code == 1) { dirty = true; ApplyEdit(); return; }
        if (code != 0) return;
        if (h == refresh) InvalidateBrowser(CapturePosition());
        else if (h == back) Back(); else if (h == breadcrumb) BackTo(0);
        else if (parentLinks.IndexOf(h) is var level && level >= 0) BackTo(level + 1);
        else if (h == gridButton || h == listButton)
        {
            var q = browser with { Grid = h == gridButton, Sort = VarColumn.Default, Descending = false };
            var pos = CapturePosition(); if (bound?.Index.Trim('[', ']').Split(',') is [_, var c] && int.TryParse(c, CultureInfo.InvariantCulture, out var col)) pos = pos with { Column = col };
            Navigate(q, pos with { Query = q, Top = -1 });
        }
        else if (h == apply) ApplyEdit(); else if (h == hold) ToggleHold(); else if (h == copy && bound is not null) CopyInspectorText(bound.Row.Address);
        else if (Array.IndexOf(steps, h) is var step && step >= 0) Nudge(new[] { -10, -1, 1, 10 }[step], true);
        else if (h == recentValues) HistoryMenu();
        else if (bound is { } item && (h == original || h == translation)) FillValue((h == original ? item.Original : item.Translation) ?? item.Row.Value);
    }

    private bool EditorPreTranslate(ref Message msg)
    {
        if (editor == 0 || GetAncestor(msg.Window, 2) != editor) return false;
        if (msg.Id == 0x20b && msg.W >> 16 == 1) { Back(); return true; }
        if (msg.Id is not (KeyDown or 0x104)) return false;
        int key = (int)msg.W; bool ctrl = GetKeyState(0x11) < 0, shift = GetKeyState(0x10) < 0, alt = GetKeyState(0x12) < 0 || msg.Id == 0x104;
        if (key is 9 or 13 or 27 or >= 0x25 and <= 0x28 && Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
        bool numeric = msg.Window == number || GetAncestor(msg.Window, 1) == number;
        bool edit = numeric || msg.Window == multiline || msg.Window == boolean;
        if ((ctrl || alt) && key == 'F') { if (!snapshotMode) { SetFocus(search); SendMessageW(search, EditSel, 0, -1); } return true; }
        if (key == 0x74) { InvalidateBrowser(CapturePosition()); return true; }
        if (ctrl && key == 'L') { ToggleHold(); return true; }
        if (ctrl && key == 'C' && (shift || msg.Window == list)) { if (bound is { } item) CopyInspectorText(shift ? item.Row.Address : item.Row.Value); return true; }
        if (alt && key == 0x25 || key == 8 && msg.Window == list) { Back(); return true; }
        if (msg.Window == list && key == 13) { EnterRow(); return true; }
        if (msg.Window == list && slice?.Grid == true && key is 0x25 or 0x27)
        { SelectCell(SelectedIndex(), gridColumn + (key == 0x25 ? -1 : 1)); RevealColumn(gridColumn + 1); return true; }
        if (msg.Window == categories && key is 0x26 or 0x28)
        {
            int next = CategoryIndex(browser.Category) + (key == 0x26 ? -1 : 1);
            if (next == 8) { SendMessageW(categories, ListSelect, key == 0x26 ? 7 : 9, 0); EditorCommand(categories, 1); return true; }
        }
        if (edit && key == 27) { dirty = false; if (numeric) SendMessageW(number, 0x14f, 0, 0); BindEditor(bound, true); LayoutEditor(); return true; }
        if (edit && key == 13)
        {
            if (msg.Window == multiline && !ctrl) DispatchNormally(ref msg);
            else { if (numeric) SendMessageW(number, 0x14f, 0, 0); ApplyEdit(); }
            return true;
        }
        if (numeric && bound?.Row.Type == "Integer" && key is 0x26 or 0x28 && !alt && SendMessageW(number, 0x157, 0, 0) == 0)
        { Nudge((key == 0x26 ? 1 : -1) * (shift ? 10 : 1), false); return true; }
        if (alt && key == 'V') { FocusEditor(); return true; }
        return false;
    }
    private void RevealColumn(int column)
    {
        var r = new Rect { Top = column }; if (SendMessageW(list, Lv + 56, SelectedIndex(), (nint)(&r)) == 0) return;
        GetClientRect(list, out var client); int dx = r.Left < 0 ? r.Left : Math.Max(0, r.Right - client.Right);
        if (dx != 0) SendMessageW(list, LvScroll, dx, 0);
    }
    private void HistoryMenu()
    {
        var menu = CreatePopupMenu(); if (menu == 0) return;
        try
        {
            for (int i = 0; i < editorOptions.Length; i++) AppendMenuW(menu, 0, (nuint)(i + 1), VariableLabels.SingleLine(editorOptions[i]).Replace("&", "&&", StringComparison.Ordinal));
            GetWindowRect(recentValues, out var r); int id = TrackPopupMenu(menu, 0x180, r.Left, r.Bottom, 0, editor, 0);
            if (id > 0 && id <= editorOptions.Length) FillValue(editorOptions[id - 1]);
        }
        finally { DestroyMenu(menu); }
    }
    internal static IEnumerable<(int Id, UiText? Label, bool Enabled)> InspectorMenu(bool writable, bool locked, bool expandable, bool lockedCategory)
    {
        yield return (1, UiText.VarEditMenu, writable); yield return (2, UiText.VarLock, writable && !locked); yield return (3, UiText.VarUnlock, locked);
        yield return (0, null, true); yield return (4, UiText.VarCopyName, true); yield return (5, UiText.VarCopyValue, true);
        yield return (6, UiText.VarCopyAddress, true); yield return (7, UiText.VarCopySet, writable); yield return (0, null, true);
        yield return (8, UiText.VarExpand, expandable); if (lockedCategory) yield return (9, UiText.VarUnlockAll, true);
    }
    private void ContextMenu(nint packed)
    {
        Pair point;
        if (packed == -1)
        {
            var r = new Rect(); SendMessageW(list, Lv + 14, SelectedIndex(), (nint)(&r)); point = new() { A = E(15), B = r.Bottom }; ClientToScreen(list, ref point);
        }
        else
        {
            point = new() { A = (short)packed, B = (short)(packed >> 16) }; var client = point; ScreenToClient(list, ref client);
            var hit = new HitInfo { Point = client }; if ((int)SendMessageW(list, LvHit, 0, (nint)(&hit)) >= 0) SelectCell(hit.Item, hit.Sub - 1);
        }
        if (bound is not { } item) return;
        var menu = CreatePopupMenu(); if (menu == 0) return;
        try
        {
            bool locked = item.Locks > 0 && !item.Row.Expandable;
            foreach (var (id, label, enabled) in InspectorMenu(item.Row.Writable, locked, item.Row.Expandable, browser.Category == VarCategory.Locked))
                AppendMenuW(menu, label is null ? 0x800u : enabled ? 0u : 1u, (nuint)id, label is { } key ? Ui[key] : null);
            switch (TrackPopupMenu(menu, 0x182, point.A, point.B, 0, editor, 0))
            {
                case 1: FocusEditor(); break; case 2: case 3: ToggleHold(); break;
                case 4: CopyInspectorText(item.Row.Address[(item.Row.Address.LastIndexOf(':') + 1)..]); break;
                case 5: CopyInspectorText(item.Row.Value); break; case 6: CopyInspectorText(item.Row.Address); break;
                case 7: CopyInspectorText($"set {Quoted(item.Row.Address)} {Quoted(item.Row.Value)}"); break;
                case 8: EnterRow(); break; case 9: editing = commands.Submit("unlock all"); break;
            }
        }
        finally { DestroyMenu(menu); }
        static string Quoted(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
