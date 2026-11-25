using System.Globalization;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private sealed record InspectorColumn(VarColumn Key, string Caption, int Width);
    private InspectorColumn[] columns = [];
    private string? columnKey;

    private void EnsureColumns(BrowserSlice s)
    {
        var key = $"{Ui.Code}/{editorDpi}/{browser.Parent}/{s.Grid}/{s.Matrix}/{s.HasTranslations}/{s.HasTranslatedNames}/{browser.Category}/{browser.Sort}/{browser.Descending}/{browser.SortCell}/{string.Join('\0', s.GridHeaders)}";
        if (columnKey == key) return; columnKey = key;
        var cols = new List<InspectorColumn>();
        void Col(VarColumn kind, UiText title, int width) => cols.Add(new(kind, Ui[title], width));
        void Parallel() { if (s.HasTranslations) Col(VarColumn.Parallel, UiText.VarParallel, 200); }
        void TranslatedName() { if (s.HasTranslatedNames) Col(VarColumn.TranslatedName, UiText.VarTranslatedName, 160); }
        if (s.Parent is null)
        {
            Col(VarColumn.Name, UiText.VarName, 200); TranslatedName(); Col(VarColumn.Category, UiText.VarCategory, 76); Col(VarColumn.Type, UiText.VarType, 100);
            Col(VarColumn.Value, UiText.VarValue, 280); Parallel(); Col(VarColumn.Locked, UiText.VarLockColumn, 54);
            Col(VarColumn.Location, browser.Category == VarCategory.Locked ? UiText.VarStatus : UiText.VarLocation, 150);
        }
        else if (s.Grid)
        {
            Col(VarColumn.Index, UiText.VarIndex, 70);
            foreach (var header in s.GridHeaders) cols.Add(new(VarColumn.Grid, header, s.Table ? Math.Clamp((int)(Measure(header) * 96L / editorDpi) + 28, 130, 320) : 90));
        }
        else
        {
            bool vector = s.Parent.Row.Type.EndsWith("[]", StringComparison.Ordinal) && !s.Matrix && !s.Parent.Type.Contains('×', StringComparison.Ordinal);
            Col(VarColumn.Index, vector ? UiText.VarOrdinal : UiText.VarIndex, 140);
            if (s.Matrix) { Col(VarColumn.Field, UiText.VarField, 140); TranslatedName(); }
            Col(VarColumn.Value, UiText.VarValue, 280);
            if (vector) Parallel();
            Col(VarColumn.Locked, UiText.VarLockColumn, 54);
        }
        SendMessageW(list, SetRedraw, 0, 0);
        // Sorting alone does not reset a user's resized or dragged columns.
        if (!columns.SequenceEqual(cols) || columnDpi != editorDpi)
        {
            for (int i = columns.Length - 1; i >= 0; i--) SendMessageW(list, Lv + 28, i, 0);
            columns = [.. cols]; columnDpi = editorDpi;
            for (int i = 0; i < columns.Length; i++)
            {
                var col = columns[i]; fixed (char* text = col.Caption)
                {
                    var info = new ColumnInfo { Mask = 0xf, Format = col.Key == VarColumn.Locked ? 2 : 0, Text = text, Sub = i, Width = E(col.Width) };
                    SendMessageW(list, Lv + 97, i, (nint)(&info));
                }
            }
        }
        var headerWindow = SendMessageW(list, LvHeader, 0, 0);
        for (int i = 0; i < columns.Length; i++)
        {
            var hd = new HeaderItem { Mask = 4 }; SendMessageW(headerWindow, 0x120b, i, (nint)(&hd)); hd.Format &= ~0x600;
            if (browser.Sort == columns[i].Key && (browser.Sort != VarColumn.Grid || browser.SortCell == i - 1)) hd.Format |= browser.Descending ? 0x200 : 0x400;
            SendMessageW(headerWindow, 0x120c, i, (nint)(&hd));
        }
        SendMessageW(list, SetRedraw, 1, 0);
    }
    private int columnDpi;
    private int SelectedIndex() => (int)SendMessageW(list, LvNext, -1, 2);
    private void SelectIndex(int index)
    {
        var state = new LvItem { StateMask = 3 }; SendMessageW(list, LvSetState, -1, (nint)(&state));
        if (index >= 0) { state.State = 3; SendMessageW(list, LvSetState, index, (nint)(&state)); }
    }
    private void SetTop(int top)
    {
        if (slice is null || slice.Total == 0) return;
        int old = (int)SendMessageW(list, LvTop, 0, 0); top = Math.Clamp(top, 0, slice.Total - 1);
        if (old == top) return;
        var r = new Rect(); SendMessageW(list, Lv + 14, old, (nint)(&r));
        SendMessageW(list, LvScroll, 0, (top - old) * Math.Max(1, r.Bottom - r.Top));
    }
    private BrowserItem? ItemAt(int index, int? column = null) => cache.TryGetValue(index, out var line) && line.Cells.Length != 0 ? line.Cells[Math.Clamp(slice?.Grid == true ? column ?? gridColumn : 0, 0, line.Cells.Length - 1)] : null;
    private void SelectCell(int row, int col)
    {
        if (slice is null || row < 0) return;
        gridColumn = Math.Clamp(col, 0, Math.Max(0, slice.GridHeaders.Length - 1));
        if (SelectedIndex() != row) { filling = true; SelectIndex(row); filling = false; }
        ChooseSelection(); InvalidateRect(list, 0, false);
    }
    private void ChooseSelection()
    {
        var selected = ItemAt(SelectedIndex()); bool same = SameTarget(bound, selected);
        if (!same) editorOptions = selected is null ? [] : [selected.Row.Value];
        BindEditor(selected, same); LayoutEditor(); refreshAfter = 0; PostMessageW(editor, BrowserUpdate, 0, 0);
    }
    private string CellText(BrowserLine line, int sub)
    {
        if ((uint)sub >= columns.Length) return "";
        var key = columns[sub].Key;
        if (slice?.Grid == true) return sub == 0 ? line.Index : line.Cells.ElementAtOrDefault(sub - 1)?.Display ?? "";
        if (line.Cells[0] is not { } row) return "…";
        return key switch
        {
            VarColumn.Name => row.Name, VarColumn.Category => VariableLabels.Category(Ui, row.Category), VarColumn.Type => row.Type,
            VarColumn.TranslatedName => row.TranslatedName,
            VarColumn.Value => row.Display, VarColumn.Location => row.Position, VarColumn.Index => row.Index, VarColumn.Field => row.Field,
            VarColumn.Locked => row.Locks == 0 ? "" : row.Row.Expandable ? "🔒 " + row.Locks.ToString(CultureInfo.InvariantCulture) : "🔒",
            VarColumn.Parallel => slice?.IndexProgress < 100 ? "…" : row.Original is { } orig ? Ui[UiText.VarOriginalPrefix] + VariableLabels.SingleLine(orig) :
                row.Translation is { } tr ? Ui[UiText.VarTranslationPrefix] + VariableLabels.SingleLine(tr) : "", _ => ""
        };
    }
    private nint? ListNotify(nint l)
    {
        var head = (NotifyHeader*)l;
        if (head->From != list || editorInitializing) return null;
        switch (head->Code)
        {
            case DispInfo:
                var item = &((DisplayInfo*)l)->Item;
                if ((item->Mask & 1) != 0 && item->Text != null && item->Capacity > 0)
                {
                    string text = cache.TryGetValue(item->Item, out var line) ? CellText(line, item->Sub) : "…";
                    int len = Math.Min(item->Capacity - 1, text.Length); text.AsSpan(0, len).CopyTo(new Span<char>(item->Text, len)); item->Text[len] = '\0';
                }
                return 0;
            case CacheHint:
                // Hints can span millions of rows (End/scroll thumb). Always fetch the actual viewport.
                if (!filling && !cache.ContainsKey((int)SendMessageW(list, LvTop, 0, 0))) { refreshAfter = 0; PostMessageW(editor, BrowserUpdate, 0, 0); } return 0;
            case ItemChanged:
                var change = (ListNotification*)l;
                if (!filling && ((change->NewState ^ change->OldState) & 2) != 0) ChooseSelection(); return 0;
            case ColumnClicked:
                int col = ((ListNotification*)l)->Sub;
                if ((uint)col < columns.Length)
                {
                    var key = columns[col].Key; var pos = CapturePosition(); var q = browser with { Sort = key, SortCell = Math.Max(0, col - 1),
                        Descending = browser.Sort == key && (key != VarColumn.Grid || browser.SortCell == col - 1) && !browser.Descending };
                    Navigate(q, pos with { Query = q });
                }
                return 0;
            case -2: case -5: // NM_CLICK / NM_RCLICK
                if (slice?.Grid == true)
                {
                    var action = (ListNotification*)l; var hit = new HitInfo { Point = action->Point };
                    if ((int)SendMessageW(list, LvHit, 0, (nint)(&hit)) >= 0) SelectCell(hit.Item, hit.Sub - 1);
                }
                return 0;
            case -3: EnterRow(); return 0;
            case CustomDraw: return CustomDrawList((ListDraw*)l);
        }
        return null;
    }
    private nint CustomDrawList(ListDraw* cd)
    {
        if (cd->Draw.Stage is 1 or 0x10001) return 0x20; // prepaint -> notify items -> notify subitems
        if (cd->Draw.Stage != 0x30001 || (uint)cd->Sub >= columns.Length) return 0;
        int i = (int)cd->Draw.Item, sub = cd->Sub; var key = columns[sub].Key;
        var row = ItemAt(i, Math.Max(0, sub - 1)); var dc = cd->Draw.Dc;
        bool grid = slice?.Grid == true;
        bool selected = i == SelectedIndex();
        uint ink = GetSysColor(8);
        if (row is not null && (key is VarColumn.Value or VarColumn.Locked or VarColumn.Grid))
        {
            if (row.Locks > 0) ink = (uint)Rgb(0, 90, 180);
            else if (key != VarColumn.Locked && row.Changed >= 0 && Environment.TickCount64 - row.Changed < 3000) ink = (uint)Rgb(202, 80, 16);
        }
        cd->Color = ink;
        bool manual = selected && (grid || ink != GetSysColor(8)) || key == VarColumn.Parallel && row is not null && (row.Original is not null || row.Translation is not null);
        if (!manual || !cache.TryGetValue(i, out var line)) return 0;
        var rect = new Rect { Top = sub, Left = 0 }; SendMessageW(list, Lv + 56, i, (nint)(&rect));
        // For subitem zero GETSUBITEMRECT returns the entire row. Use the header's actual, scroll-adjusted bounds.
        var headerRect = new Rect(); SendMessageW(SendMessageW(list, LvHeader, 0, 0), 0x1207, sub, (nint)(&headerRect));
        rect.Right = rect.Left + headerRect.Right - headerRect.Left;
        bool active = grid && sub == gridColumn + 1;
        FillRect(dc, ref rect, active ? GetSysColorBrush(13) : selected ? lightBrush : GetSysColorBrush(5));
        rect.Left += E(6); rect.Right -= E(3); SetBkMode(dc, 1);
        string text = CellText(line, sub);
        if (key == VarColumn.Parallel && row is not null)
        {
            string prefix = Ui[row.Original is not null ? UiText.VarOriginalPrefix : UiText.VarTranslationPrefix];
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                var old = SelectObject(dc, editorSmall); SetTextColor(dc, GetSysColor(17)); DrawTextW(dc, prefix, -1, ref rect, 0x824);
                rect.Left += Measure(prefix, editorSmall); SelectObject(dc, old); text = text[prefix.Length..];
            }
        }
        SetTextColor(dc, active ? GetSysColor(14) : ink); DrawTextW(dc, text, -1, ref rect, key == VarColumn.Locked ? 0x8825u : 0x8824u); return 4; // CDRF_SKIPDEFAULT
    }
    private void DrawCategory(DrawItem* d)
    {
        var r = d->Rect; bool selected = (d->State & 1) != 0; var dc = d->Dc;
        FillRect(dc, ref r, GetSysColorBrush(selected ? 13 : 5));
        if (d->Item > 10) return;
        r.Left += E(8); r.Right -= E(8);
        if (d->Item == 8) { r.Top = (r.Top + r.Bottom) / 2; r.Bottom = r.Top + 1; FillRect(dc, ref r, GetSysColorBrush(16)); return; }
        var cat = CategoryAt((int)d->Item); string label = VariableLabels.Category(Ui, cat);
        SetBkMode(dc, 1); SetTextColor(dc, GetSysColor(selected ? 14 : 8)); DrawTextW(dc, label, -1, ref r, 0x824);
        if (slice?.Counts[(int)cat] is { } count)
        {
            var text = browser.Type != VarType.All || browser.Search.Length > 0 ? $"{count.Matches}/{count.Total}" : count.Total.ToString(CultureInfo.InvariantCulture);
            SetTextColor(dc, GetSysColor(selected ? 14 : 17)); DrawTextW(dc, text, -1, ref r, 0x826);
        }
    }
}
