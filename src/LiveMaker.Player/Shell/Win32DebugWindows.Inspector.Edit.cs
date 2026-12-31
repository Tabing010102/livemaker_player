using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private string[] displayedOptions = [];
    private (string? Type, bool Multi) editLayout;
    private string? cue;
    private void StartDraft() { draftRevision++; if (!dirty) draftTarget = bound?.Row; dirty = true; }
    // ES_MULTILINE does not implement EM_SETCUEBANNER. Draw its cue without inserting draft text.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint MultilineCueProc(nint h, uint msg, nuint w, nint l, nuint id, nuint data)
    {
        var result = DefSubclassProc(h, msg, w, l);
        if (msg is 0xf or 0x318 && current is { multi: not null, cue.Length: > 0 } ui && GetWindowTextLengthW(h) == 0)
        {
            var dc = w == 0 ? GetDC(h) : (nint)w; GetClientRect(h, out var r); r.Left += ui.E(3); r.Top += ui.E(2);
            nint font = SelectObject(dc, ui.editorFont); int mode = SetBkMode(dc, 1); uint ink = SetTextColor(dc, Win32Theme.MutedText);
            DrawTextW(dc, ui.cue, -1, ref r, 0x820); SetTextColor(dc, ink); SetBkMode(dc, mode); SelectObject(dc, font);
            if (w == 0) ReleaseDC(h, dc);
        }
        return result;
    }
    private void BindEditor(BrowserItem? item, bool same)
    {
        bool wasFilling = filling; filling = true;
        if (!same) { dirty = false; editBase = null; draftTarget = null; }
        bound = item; bool many = multi is not null, can = many ? multi!.CommonType is not null : item?.Row.Writable == true || dirty && draftTarget?.Writable == true,
            locked = many ? multi!.AllLocked : item is { Locks: > 0, Row.Expandable: false };
        if (editLayout != (EditorType, many)) { editLayout = (EditorType, many); layoutDirty = true; }
        bool pair = item?.Original is not null || item?.Translation is not null;
        EnableWindow(number, can); EnableWindow(multiline, can); EnableWindow(boolean, can); EnableWindow(apply, can);
        EnableWindow(hold, can || locked || many && multi!.Types.Skip(1).Take(4).Sum() > 0); EnableWindow(copy, many || item is not null);
        EnableWindow(batchButton, many || item is not null); EnableWindow(recentValues, !many && can && editorOptions.Length != 0);
        EnableWindow(original, !many && can && pair); EnableWindow(translation, !many && can && pair);
        foreach (var step in steps) EnableWindow(step, can);
        Caption(hold, Ui[locked ? UiText.VarUnlock : UiText.VarLock], true);
        string value = !many && item is { Row.Expandable: false } ? item.Row.Value : "";
        string nextCue = many ? can ? Ui.Format(UiText.VarNewValues, multi!.Total) : Ui[UiText.VarMixed] : "";
        if (many && !can) value = nextCue; // Disabled native combo edits suppress their cue banner.
        if (cue != nextCue)
        {
            cue = nextCue; SendText(number, 0x1703, 0, cue); SendText(boolean, 0x1703, 0, cue);
            SendText(GetDlgItem(number, 1001), 0x1501, 1, cue); InvalidateRect(multiline, 0, false);
        }
        if (!dirty && ActiveInput() == number && !displayedOptions.SequenceEqual(editorOptions) && SendMessageW(number, 0x157, 0, 0) == 0)
        {
            var selection = SendMessageW(number, 0x140, 0, 0); Items(number, editorOptions, -1); displayedOptions = editorOptions;
            SetWindowTextW(number, value); SendMessageW(number, 0x142, 0, selection);
        }
        if (!dirty && (ActiveInput() == multiline || SendMessageW(ActiveInput(), 0x157, 0, 0) == 0))
        {
            var h = ActiveInput(); if (h == boolean) { int i = many ? -1 : value == "TRUE" ? 0 : 1; if ((int)SendMessageW(boolean, ComboSelection, 0, 0) != i) SendMessageW(boolean, ComboSelect, i, 0); }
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
        else if (item is { Row.Expandable: true }) info += " · " + Ui[UiText.VarExpandHint];
        else if (item is { Row.Writable: false }) info += " · " + Ui[UiText.VarReadOnly];
        if (item?.FrameRestore == true) info += " · " + Ui[UiText.VarFrameRestore];
        Caption(detail, many ? Ui.Format(UiText.VarSelected, multi!.Total, multi.Description(Ui)) : info);
        Caption(gameValue, !many && dirty && value != editBase ? Ui.Format(UiText.VarGameValue, VariableLabels.SingleLine(value)) : "", true);
        filling = wasFilling;
    }
    private string Draft() => EditorType == "Boolean" ? SendMessageW(boolean, ComboSelection, 0, 0) == 0 ? "TRUE" : "FALSE" :
        !dirty && multi is null && bound is not null ? bound.Row.Value : Text(ActiveInput());

    private void ApplyEdit()
    {
        if (slice?.MissingParent == true) return;
        if (Selection() is { Count: > 1 } s) { if (multi?.CommonType is { } kind) SubmitEdit(commands.Batch(s, new(BatchOperation.Set, Draft(), RequiredType: kind), editorSession), true); }
        else if ((draftTarget ?? bound?.Row) is { Writable: true } target) SubmitEdit(commands.Set(target, Draft(), editorSession), true);
    }
    private void ToggleHold(bool? unlock = null)
    {
        if (slice?.MissingParent == true) return;
        if (Selection() is { Count: > 1 } s)
        {
            var op = unlock switch { null => BatchOperation.ToggleLock, true => BatchOperation.Unlock, false => BatchOperation.Lock };
            SubmitEdit(commands.Batch(s, new(op, dirty ? Draft() : null, RequiredType: dirty ? multi?.CommonType : null), editorSession), !(unlock ?? multi?.AllLocked == true)); return;
        }
        if (bound is not { Row.Expandable: false } item) return;
        if (item.Locks > 0) SubmitEdit(commands.Release(item.Row, editorSession));
        else if (item.Row.Writable) SubmitEdit(commands.Hold(draftTarget ?? item.Row, dirty ? Draft() : null, editorSession), true);
    }
    private void Nudge(int delta, bool commit)
    {
        if (EditorType != "Integer") return;
        if (multi is not null && commit && Selection() is { } s) { SubmitEdit(commands.Batch(s, new(BatchOperation.Add, delta.ToString(CultureInfo.InvariantCulture), RequiredType: "Integer"), editorSession)); return; }
        string input = Text(number); if (multi is not null && input.Length == 0) input = "0";
        if (!int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || (long)n + delta is < int.MinValue or > int.MaxValue)
        { resultSuccess = false; resultText = $"✗ {DateTime.Now:HH:mm:ss}  " + Ui.Format(UiText.InvalidValue, Text(number)); UpdateNotice(); return; }
        StartDraft(); SetWindowTextW(number, (n + delta).ToString(CultureInfo.InvariantCulture)); if (commit) ApplyEdit();
    }
    private void FillValue(string s) { StartDraft(); SetWindowTextW(multiline, s.ReplaceLineEndings("\r\n")); FocusEditor(); }
    private void EditorCommand(nint h, int code)
    {
        if (h == search && code == 0x300) { Navigate(browser with { Search = Text(search) }, delay: 250); return; }
        if (h == compare && code == 1 && slice?.Snapshot is not null) { Navigate(browser with { Compare = (VarCompare)SendMessageW(compare, ComboSelection, 0, 0) }); return; }
        if ((h == match || h == textMode || h == typeMode) && code == 1)
        {
            int i = (int)SendMessageW(h, ComboSelection, 0, 0);
            if (i >= 0) Navigate(h == match ? browser with { Match = (VarMatch)i } : h == textMode ? browser with { Text = (VarText)i } : browser with { Type = (VarType)i }); return;
        }
        if (h == categories && code == 1)
        {
            int i = (int)SendMessageW(h, ListSelection, 0, 0);
            if (i is < 0 or 8) { SendMessageW(categories, ListSelect, CategoryIndex(browser.Category), 0); return; }
            navigation.Clear(); Navigate(browser with { Category = CategoryAt(i), Parent = null, Grid = null }); return;
        }
        if (h == textMode && code == 8 && pendingTextOptions is not null) { PostMessageW(editor, BrowserUpdate, 0, 0); return; }
        if (h == multiline && code == 0x300 || h == number && code is 5 or 1) { StartDraft(); return; }
        if (h == boolean && code == 1) { StartDraft(); ApplyEdit(); return; }
        if (code != 0) return;
        if (h == refresh) RefreshQuery();
        else if (h == recordSnapshot && recording is null) recording = commands.RecordSnapshot(SendMessageW(withinResults, 0xf0, 0, 0) != 0 ? browser : null, editorSession);
        else if (h == automatic) { autoRefresh = SendMessageW(automatic, 0xf0, 0, 0) != 0; if (autoRefresh) refreshAfter = 0; }
        else if (h == batchButton) OpenBatch(); else if (h == undoButton || h == redoButton) SubmitEdit(commands.InspectorCommand(h == undoButton ? "undo" : "redo", editorSession));
        else if (h == back) Back(); else if (h == breadcrumb) BackTo(0);
        else if (parentLinks.IndexOf(h) is var level && level >= 0) BackTo(level + 1);
        else if (h == gridButton || h == listButton)
        {
            var q = browser with { Grid = h == gridButton };
            var pos = CapturePosition(); if (bound?.Index.Trim('[', ']').Split(',') is [_, var c] && int.TryParse(c, CultureInfo.InvariantCulture, out var col)) pos = pos with { Column = col };
            Navigate(q, pos with { Query = q, Top = -1 });
        }
        else if (h == apply) ApplyEdit(); else if (h == hold) ToggleHold(); else if (h == copy) CopySelected(6);
        else if (Array.IndexOf(steps, h) is var step && step >= 0) Nudge(new[] { -10, -1, 1, 10 }[step], true);
        else if (h == recentValues) HistoryMenu();
        else if (bound is { } item && (h == original || h == translation)) FillValue((h == original ? item.Original : item.Translation) ?? item.Row.Value);
    }

    private bool EditorPreTranslate(ref Message msg)
    {
        if (batchWindow != 0 && GetAncestor(msg.Window, 2) == batchWindow) return BatchPreTranslate(ref msg);
        if (editor == 0 || GetAncestor(msg.Window, 2) != editor) return false;
        if (msg.Id == 0x20b && msg.W >> 16 == 1) { Back(); return true; }
        if (msg.Id is not (KeyDown or 0x104)) return false;
        int key = (int)msg.W; bool ctrl = GetKeyState(0x11) < 0, shift = GetKeyState(0x10) < 0, alt = GetKeyState(0x12) < 0 || msg.Id == 0x104;
        if (key is 9 or 13 or 27 or >= 0x25 and <= 0x28 && Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
        bool numeric = msg.Window == number || GetAncestor(msg.Window, 1) == number;
        bool edit = numeric || msg.Window == multiline || msg.Window == boolean;
        if ((ctrl || alt) && key == 'F') { if (!snapshotMode) { SetFocus(search); SendMessageW(search, EditSel, 0, -1); } return true; }
        if (key == 0x74) { RefreshQuery(); return true; }
        if (ctrl && key == 'A' && msg.Window == list) { SelectAllRows(); return true; }
        if (ctrl && key == 'B') { OpenBatch(); return true; }
        if (ctrl && key is 'Z' or 'Y')
        {
            if (msg.Window == search || edit && msg.Window != boolean) return false;
            SubmitEdit(commands.InspectorCommand(key == 'Y' || shift ? "redo" : "undo", editorSession)); return true;
        }
        if (ctrl && key == 'L') { ToggleHold(); return true; }
        if (ctrl && key == 'C' && (shift || msg.Window == list)) { CopySelected(shift ? 6 : 5); return true; }
        if (alt && key == 0x25 || key == 8 && msg.Window == list) { Back(); return true; }
        if (msg.Window == list && key == 13) { EnterRow(); return true; }
        if (msg.Window == list && slice?.Grid == true && key is 0x25 or 0x27)
        { SelectCell(SelectedIndex(), gridColumn + (key == 0x25 ? -1 : 1)); RevealColumn(gridColumn + 1); return true; }
        if (msg.Window == categories && key is 0x26 or 0x28)
        {
            int next = CategoryIndex(browser.Category) + (key == 0x26 ? -1 : 1);
            if (next == 8) { SendMessageW(categories, ListSelect, key == 0x26 ? 7 : 9, 0); EditorCommand(categories, 1); return true; }
        }
        if (edit && key == 27) { dirty = false; draftTarget = null; if (numeric) SendMessageW(number, 0x14f, 0, 0); BindEditor(bound, true); LayoutEditor(); return true; }
        if (edit && key == 13)
        {
            if (msg.Window == multiline && !ctrl) DispatchNormally(ref msg);
            else { if (numeric) SendMessageW(number, 0x14f, 0, 0); ApplyEdit(); }
            return true;
        }
        if (numeric && EditorType == "Integer" && key is 0x26 or 0x28 && !alt && SendMessageW(number, 0x157, 0, 0) == 0)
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
            var options = editorOptions;
            for (int i = 0; i < options.Length; i++) AppendMenuW(menu, 0, (nuint)(i + 1), VariableLabels.SingleLine(options[i]).Replace("&", "&&", StringComparison.Ordinal));
            GetWindowRect(recentValues, out var r); int id = TrackPopupMenu(menu, 0x180, r.Left, r.Bottom, 0, editor, 0);
            if (id > 0 && id <= options.Length) FillValue(options[id - 1]);
        }
        finally { DestroyMenu(menu); }
    }
    internal static IEnumerable<(int Id, UiText? Label, bool Enabled)> InspectorMenu(bool writable, bool locked, bool expandable, bool lockedCategory, bool multiple = false)
    {
        if (!multiple) yield return (1, UiText.VarEditMenu, writable);
        yield return (10, UiText.BatchMenu, true); yield return (2, multiple ? UiText.BatchLockMenu : UiText.VarLock, writable && (!locked || multiple)); yield return (3, multiple ? UiText.BatchUnlockMenu : UiText.VarUnlock, locked);
        yield return (0, null, true); yield return (4, UiText.VarCopyName, true); yield return (5, UiText.VarCopyValue, true);
        yield return (6, multiple ? UiText.BatchCopyAddress : UiText.VarCopyAddress, true); yield return (7, UiText.VarCopySet, writable); yield return (0, null, true);
        yield return multiple ? (11, UiText.CSelectAll, true) : (8, UiText.VarExpand, expandable); if (lockedCategory) yield return (9, UiText.VarUnlockAll, true);
    }
    private void CopySelected(int format) { if (Selection() is { Count: > 0 } s) copying = commands.CopyVariables(s, format, editorSession); }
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
            var hit = new HitInfo { Point = client };
            if ((int)SendMessageW(list, LvHit, 0, (nint)(&hit)) >= 0 && (!chosen.Has(hit.Item) || slice?.Grid == true && hit.Sub > 0 && hit.Sub - 1 != gridColumn)) SelectCell(hit.Item, hit.Sub - 1);
        }
        if (bound is not { } item) return;
        var menu = CreatePopupMenu(); if (menu == 0) return;
        try
        {
            bool locked = item.Locks > 0 && !item.Row.Expandable;
            foreach (var (id, label, enabled) in InspectorMenu(multi is null ? item.Row.Writable : multi.Types.Skip(1).Take(4).Sum() > 0, multi?.Locked > 0 || locked, item.Row.Expandable || CanEnterHit(item), browser.Category == VarCategory.Locked, Selection() is { Count: > 1 }))
                AppendMenuW(menu, label is null ? 0x800u : enabled ? 0u : 1u, (nuint)id, label is { } key ? Ui[key] + (id == 11 ? "\tCtrl+A" : "") : null);
            switch (TrackPopupMenu(menu, 0x182, point.A, point.B, 0, editor, 0))
            {
                case 1: FocusEditor(); break; case 2: ToggleHold(false); break; case 3: ToggleHold(true); break;
                case var id and >= 4 and <= 7: CopySelected(id); break;
                case 8: EnterRow(); break; case 9: SubmitEdit(commands.InspectorCommand("unlock all", editorSession)); break;
                case 10: OpenBatch(); break; case 11: SelectAllRows(); break;
            }
        }
        finally { DestroyMenu(menu); }
    }
}
