using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed partial class Win32DebugWindows
{
    private nint editor, searchLabel, search, back, prev, next, range, list, editLabel, value, apply, status;
    private VariableQuery query = new();
    private Task<VariablePage>? inspecting;
    private VariableQuery? requested;
    private VariablePage? page;
    private Task<DebugReply>? editing;
    private long refreshAfter;

    private void ShowEditor()
    {
        if (editor == 0)
        {
            editor = Top(Ui[UiText.InspectorTitle], 850, 570);
            searchLabel = Control(editor, 201, "STATIC", Ui[UiText.Search]);
            search = Control(editor, 202, "EDIT", "", TabStop | 0x80, border: true);
            back = Control(editor, 203, "BUTTON", Ui[UiText.All], TabStop);
            prev = Control(editor, 204, "BUTTON", "◀", TabStop); next = Control(editor, 205, "BUTTON", "▶", TabStop);
            range = Control(editor, 206, "STATIC", "");
            list = Control(editor, 207, "LISTBOX", "", TabStop | VScroll | 0x100000 | 0x100 | 1, border: true); // HSCROLL, NOINTEGRALHEIGHT, NOTIFY
            SendMessageW(list, 0x194, Scale(2200), 0); // LB_SETHORIZONTALEXTENT
            editLabel = Control(editor, 208, "STATIC", Ui[UiText.Value]);
            value = Control(editor, 209, "EDIT", "", TabStop | VScroll | 4 | 0x40 | 0x1000, border: true);
            apply = Control(editor, 210, "BUTTON", Ui[UiText.Apply], TabStop);
            status = Control(editor, 211, "STATIC", Ui[UiText.ExpandHint]);
            LayoutEditor(); SelectRow();
        }
        ShowWindow(editor, 5); SetForegroundWindow(editor); SetFocus(search);
        refreshAfter = 0; RefreshEditor();
    }

    /// <summary>Inspector-window messages after the shared ones; null falls through to DefWindowProc.</summary>
    private nint? EditorMessage(uint msg, nuint w, nint l)
    {
        switch (msg)
        {
            case Size: LayoutEditor(); return 0;
            case Command: EditorCommand(l, (int)(w >> 16)); return 0;
        }
        return null;
    }

    /// <summary>Enter applies the value or expands the row; a string value keeps plain Enter as a newline (Ctrl+Enter applies).</summary>
    private bool EditorPreTranslate(ref Message msg)
    {
        if (editor == 0 || msg.Id != KeyDown || msg.W != 13 || msg.Window != value && msg.Window != list) return false;
        if (Composing(msg.Window) || msg.Window == value && Selected()?.Type == "String" && GetKeyState(0x11) >= 0) DispatchNormally(ref msg);
        else if (msg.Window == value) ApplyEdit(); else Expand();
        return true;
    }

    private void EditorTick(bool languageChanged)
    {
        if (editor == 0) return;
        if (languageChanged) TranslateEditor();
        if (IsWindowVisible(editor)) RefreshEditor();
    }

    private void TranslateEditor()
    {
        SetWindowTextW(editor, Ui[UiText.InspectorTitle]); SetWindowTextW(searchLabel, Ui[UiText.Search]); SetWindowTextW(back, Ui[UiText.All]);
        SetWindowTextW(editLabel, Ui[UiText.Value]); SetWindowTextW(apply, Ui[UiText.Apply]); SetRowHint(Selected());
        if (page is not null) ShowRange(page);
    }
    private void ShowRange(VariablePage p) => SetWindowTextW(range, (query.Parent ?? Ui[UiText.Variables]) + "   ·   " + p.Range);
    private void SetRowHint(VariableRow? row) => SetWindowTextW(status, row is null ? Ui[UiText.ExpandHint] :
        row.Address + (row.Expandable ? "  ·  " + Ui[UiText.Expand] : row.Writable ? "" : "  ·  " + Ui[UiText.ReadOnly]));

    private void LayoutEditor()
    {
        var (pad, line, gap, width, height) = Metrics(editor);
        int label = Scale(108), button = Scale(108), small = Scale(45), second = pad + line + gap;
        int listTop = second + line + gap, editTop = height - pad - line * 3 - gap;
        Move(searchLabel, pad, pad + 3, label, line); Move(search, pad + label, pad, width - label, line);
        Move(back, pad, second, button, line); Move(prev, pad + button + gap, second, small, line);
        Move(next, pad + button + small + 2 * gap, second, small, line);
        int info = button + 2 * small + 3 * gap; Move(range, pad + info, second + 3, width - info, line);
        Move(list, pad, listTop, width, editTop - listTop - gap);
        Move(editLabel, pad, editTop + 3, label, line); Move(value, pad + label, editTop, width - label - button - gap, line * 2);
        Move(apply, pad + width - button, editTop, button, line); Move(status, pad, editTop + line * 2 + gap, width, line);
    }
    private void EditorCommand(nint control, int notification)
    {
        if (control == search && notification == 0x300) Navigate(query with { Search = Text(search), Offset = 0 }); // EN_CHANGE
        else if (control == list && notification == 1) SelectRow();
        else if (control == list && notification == 2) Expand();
        else if (notification == 0)
        {
            if (control == apply) ApplyEdit();
            else if (control == back) ChangeParent(null);
            else if (control == prev) Navigate(query with { Offset = Math.Max(0, (page?.Offset ?? 0) - VariablePage.Size) });
            else if (control == next) Navigate(query with { Offset = (page?.Offset ?? 0) + VariablePage.Size });
        }
    }
    private void Navigate(VariableQuery change)
    {
        query = change; refreshAfter = 0;
        page = null; SendMessageW(list, ListClear, 0, 0); SelectRow();
    }
    private void ChangeParent(string? parent) { SetWindowTextW(search, ""); Navigate(new(Parent: parent)); }
    private void Expand() { if (Selected() is { Expandable: true } row) ChangeParent(row.Address); }
    private VariableRow? Selected()
    {
        int index = (int)SendMessageW(list, ListSelection, 0, 0);
        return page is not null && (uint)index < page.Rows.Length ? page.Rows[index] : null;
    }
    private void SelectRow()
    {
        var row = Selected(); bool writable = row?.Writable == true;
        EnableWindow(apply, writable); EnableWindow(value, writable);
        SetWindowTextW(value, writable ? row!.Value : "");
        SetRowHint(row);
    }
    private void ApplyEdit()
    {
        if (editing is null && Selected() is { Writable: true } row) editing = commands.Set(row, Text(value));
    }
    private void RefreshEditor()
    {
        // At most one snapshot in flight. No synchronous UI↔game wait, including when focus pauses playback.
        if (editing is { IsCompleted: true } edit)
        {
            editing = null;
            if (!edit.IsCanceled) SetWindowTextW(status, edit.IsFaulted ? edit.Exception!.GetBaseException().Message : edit.Result.Text);
            refreshAfter = 0;
        }
        if (inspecting is { IsCompleted: true } snapshot)
        {
            inspecting = null;
            if (snapshot.IsFaulted)
            {
                var message = snapshot.Exception!.GetBaseException().Message;
                if (requested == query) { if (query.Parent is not null) ChangeParent(null); SetWindowTextW(status, message); }
            }
            else if (!snapshot.IsCanceled && requested == query) Display(snapshot.Result);
        }
        if (inspecting is null && Environment.TickCount64 >= refreshAfter)
        {
            requested = query; inspecting = commands.Inspect(query); refreshAfter = Environment.TickCount64 + 350;
        }
    }
    private void Display(VariablePage fresh)
    {
        if (page is not null && fresh.Total == page.Total && fresh.Offset == page.Offset && fresh.Rows.SequenceEqual(page.Rows)) return;
        var old = Selected(); int top = (int)SendMessageW(list, ListTop, 0, 0);
        SendMessageW(list, SetRedraw, 0, 0); SendMessageW(list, ListClear, 0, 0);
        page = fresh;
        foreach (var row in fresh.Rows)
        {
            string line = row.ToString().ReplaceLineEndings(" ↵ ");
            SendText(list, ListAdd, 0, line.Length > 1000 ? line[..1000] + "…" : line);
        }
        int selected = old is null ? -1 : Array.FindIndex(fresh.Rows, r => r.Address == old.Address && r.Identity == old.Identity && r.Type == old.Type && r.Context == old.Context);
        SendMessageW(list, ListSelect, selected, 0); SendMessageW(list, ListSetTop, top, 0);
        SendMessageW(list, SetRedraw, 1, 0); InvalidateRect(list, 0, true);
        if (selected < 0) SelectRow(); // Do not overwrite a pending edit when live values refresh.
        EnableWindow(back, query.Parent is not null); EnableWindow(prev, fresh.Offset > 0); EnableWindow(next, fresh.Offset + fresh.Rows.Length < fresh.Total);
        ShowRange(fresh);
    }
}
