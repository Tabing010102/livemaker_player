using System.Globalization;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private sealed record InspectorColumn(VarColumn Key, string Caption, int Width);
    private InspectorColumn[] columns = [];
    private string? columnKey;
    private string? columnParent;

    private void EnsureColumns(BrowserSlice s)
    {
        var key = $"{Ui.Code}/{editorDpi}/{browser.Parent}/{s.Grid}/{s.Matrix}/{s.HasTranslations}/{s.HasTranslatedNames}/{browser.Category}/{browser.Compare != VarCompare.All}/{browser.Sort}/{browser.Descending}/{browser.SortCell}/{string.Join('\0', s.GridHeaders)}";
        if (columnKey == key) return; columnKey = key;
        var cols = new List<InspectorColumn>();
        void Col(VarColumn kind, UiText title, int width) => cols.Add(new(kind, Ui[title], width));
        void Parallel() { if (s.HasTranslations) Col(VarColumn.Parallel, UiText.VarParallel, 200); }
        void TranslatedName() { if (s.HasTranslatedNames) Col(VarColumn.TranslatedName, UiText.VarTranslatedName, 160); }
        void Values(int width = 280) { Col(VarColumn.Value, UiText.VarValue, width); if (browser.Compare != VarCompare.All) Col(VarColumn.Snapshot, UiText.VarSnapshotValue, 160); }
        if (s.Parent is null)
        {
            Col(VarColumn.Name, UiText.VarName, 178); TranslatedName(); Col(VarColumn.Category, UiText.VarCategory, 76); Col(VarColumn.Type, UiText.VarType, 88);
            Values(240); Parallel(); Col(VarColumn.Locked, UiText.VarLockColumn, 52);
            Col(VarColumn.Location, browser.Category == VarCategory.Locked ? UiText.VarStatus : UiText.VarLocation, 136);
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
            Values();
            if (vector) Parallel();
            Col(VarColumn.Locked, UiText.VarLockColumn, 54);
        }
        SendMessageW(list, SetRedraw, 0, 0);
        // Sorting alone does not reset a user's resized or dragged columns.
        if (!columns.SequenceEqual(cols) || columnDpi != editorDpi)
        {
            // Optional parallel-text columns can arrive or go away during a refresh. Retain the
            // logical widths and ordering of the columns common to both schemas.
            var saved = new Dictionary<(VarColumn, int), (int Width, int Order)>();
            var order = new int[columns.Length];
            static (VarColumn, int) Id(InspectorColumn c, int i) => (c.Key, c.Key == VarColumn.Grid ? i : 0);
            if (columnParent == browser.Parent && columns.Length > 0)
            {
                fixed (int* p = order) SendMessageW(list, Lv + 59, order.Length, (nint)p);
                for (int i = 0; i < order.Length; i++) saved[Id(columns[order[i]], order[i])] = ((int)SendMessageW(list, Lv + 29, order[i], 0), i);
            }
            for (int i = columns.Length - 1; i >= 0; i--) SendMessageW(list, Lv + 28, i, 0);
            columns = [.. cols]; int previousDpi = columnDpi; columnDpi = editorDpi; columnParent = browser.Parent;
            for (int i = 0; i < columns.Length; i++)
            {
                var col = columns[i]; fixed (char* text = col.Caption)
                {
                    var info = new ColumnInfo { Mask = 0xf, Format = col.Key == VarColumn.Locked ? 2 : 0, Text = text, Sub = i, Width = E(col.Width) };
                    if (saved.TryGetValue(Id(col, i), out var keep)) info.Width = (int)Math.Round(keep.Width * (double)editorDpi / previousDpi);
                    SendMessageW(list, Lv + 97, i, (nint)(&info));
                }
            }
            if (saved.Count > 0)
            {
                var retained = Enumerable.Range(0, columns.Length).Where(i => saved.ContainsKey(Id(columns[i], i))).OrderBy(i => saved[Id(columns[i], i)].Order).ToList();
                for (int i = 0; i < columns.Length; i++) if (!saved.ContainsKey(Id(columns[i], i)))
                    retained.Insert(columns[i].Key == VarColumn.Snapshot ? retained.IndexOf(i - 1) + 1 : Math.Min(i, retained.Count), i);
                var updated = retained.ToArray(); fixed (int* p = updated) SendMessageW(list, Lv + 58, updated.Length, (nint)p);
            }
        }
        var headerWindow = SendMessageW(list, LvHeader, 0, 0);
        for (int i = 0; i < columns.Length; i++)
        {
            var hd = new HeaderItem { Mask = 4 }; SendMessageW(headerWindow, 0x120b, i, (nint)(&hd)); hd.Format &= ~0x600;
            if (IsSortedColumn(i)) hd.Format |= browser.Descending ? 0x200 : 0x400;
            SendMessageW(headerWindow, 0x120c, i, (nint)(&hd));
        }
        SendMessageW(list, SetRedraw, 1, 0);
    }
    private int columnDpi;
    private void RedrawChanges(int index, BrowserLine before, BrowserLine after, BrowserSlice old, BrowserSlice current, long now)
    {
        var row = new Rect(); nint header = SendMessageW(list, LvHeader, 0, 0);
        for (int col = 0; col < columns.Length; col++)
        {
            var key = columns[col].Key; int cell = current.Grid ? col - 1 : 0;
            var a = before.Cells.ElementAtOrDefault(cell); var b = after.Cells.ElementAtOrDefault(cell);
            bool color = key is VarColumn.Value or VarColumn.Grid or VarColumn.Locked && (a?.Locks > 0) != (b?.Locks > 0) ||
                key is VarColumn.Value or VarColumn.Grid && Hot(a, paintedAt) != Hot(b, now);
            bool indexReady = key == VarColumn.Parallel && (old.IndexProgress < 100) != (current.IndexProgress < 100);
            if (!color && !indexReady && (a == b && before.Index == after.Index || CellText(before, col) == CellText(after, col))) continue;
            if (row.Bottom == 0 && SendMessageW(list, Lv + 14, index, (nint)(&row)) == 0) return;
            Rect rect = default; SendMessageW(header, 0x1207, col, (nint)(&rect)); MapWindowPoints(header, list, ref rect, 2);
            rect.Top = row.Top; rect.Bottom = row.Bottom; InvalidateRect(list, (nint)(&rect), false);
        }
        static bool Hot(BrowserItem? item, long t) => item is { Changed: >= 0 } && t - item.Changed < 3000;
    }
    private int SelectedIndex()
    {
        int focus = (int)SendMessageW(list, LvNext, -1, 1);
        return chosen.Has(focus) ? focus : (int)SendMessageW(list, LvNext, -1, 2);
    }
    private void SetState(int row, uint mask, uint bits)
    { var state = new LvItem { StateMask = mask, State = bits }; SendMessageW(list, LvSetState, row, (nint)(&state)); }
    private void SelectIndex(int index)
    {
        SetState(-1, 3, 0); if (index >= 0) SetState(index, 3, 3); chosen = RowSet.One(index);
    }
    private void RestoreSelection(BrowserSelection s, bool resized)
    {
        if (!chosen.Same(s.Chosen) || resized && (s.Chosen.IsAll || (int)SendMessageW(list, Lv + 50, 0, 0) != s.Count))
        {
            bool dense = s.Count > s.Rows.Total / 2;
            SetState(-1, 2, dense ? 2u : 0);
            if (!s.Chosen.IsAll)
            {
                int end = 0;
                foreach (var r in s.Chosen.Intervals(s.Rows.Total))
                {
                    if (dense) { for (int i = end; i < r.First; i++) SetState(i, 2, 0); }
                    else for (int i = r.First; i <= r.Last; i++) SetState(i, 2, 2);
                    end = r.Last + 1;
                }
                if (dense) for (int i = end; i < s.Rows.Total; i++) SetState(i, 2, 0);
            }
            chosen = s.Chosen;
        }
        if ((int)SendMessageW(list, LvNext, -1, 1) != s.Focus) SetState(s.Focus, 1, s.Focus < 0 ? 0u : 1u);
    }
    private void SelectAllRows()
    {
        if (slice is not { Total: > 0 } s) return;
        filling = true; RestoreSelection(new(s.Rows, RowSet.All, Math.Max(0, SelectedIndex()), gridColumn), false); filling = false; ChooseSelection();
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
        if (SelectedIndex() != row) { filling = true; if (chosen.Has(row)) SetState(row, 1, 1); else SelectIndex(row); filling = false; }
        ChooseSelection(); InvalidateRect(list, 0, false);
    }
    private void ChooseSelection()
    {
        if (slice?.MissingParent == true) return;
        generation++; dirty = false; draftTarget = null; multi = null;
        var selected = ItemAt(SelectedIndex()); editorOptions = selected is null ? [] : [selected.Row.Value];
        BindEditor(selected, false); LayoutEditor(); refreshAfter = 0; PostMessageW(editor, BrowserUpdate, 0, 0);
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
            VarColumn.Snapshot => row.Snapshot is { } before ? VariableLabels.SingleLine(VariableInspector.Raw(before)) : "",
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
                var hint = (CacheNotification*)l;
                if (!filling && slice is { Total: > 0 } && (!cache.ContainsKey(hint->First) || !cache.ContainsKey(hint->Last))) { refreshAfter = 0; PostMessageW(editor, BrowserUpdate, 0, 0); } return 0;
            case ItemChanged:
                var change = (ListNotification*)l;
                if (!filling && slice is { } data && ((change->NewState ^ change->OldState) & 3) != 0)
                {
                    if (((change->NewState ^ change->OldState) & 2) != 0) chosen = change->Item == -1 ? (change->NewState & 2) != 0 ? RowSet.All : RowSet.Empty :
                        chosen.With(change->Item, change->Item, (change->NewState & 2) != 0, data.Total);
                    ChooseSelection();
                }
                return 0;
            case -115: // LVN_ODSTATECHANGED: shift+click/arrow and native all-items changes
                var od = (CacheNotification*)l;
                if (!filling && slice is { } view && ((od->NewState ^ od->OldState) & 2) != 0)
                { chosen = chosen.With(od->First, od->Last, (od->NewState & 2) != 0, view.Total); ChooseSelection(); }
                return 0;
            case ColumnClicked:
                int col = ((ListNotification*)l)->Sub;
                if ((uint)col < columns.Length)
                {
                    SortColumn(col, IsSortedColumn(col) && !browser.Descending);
                }
                return 0;
            case -2: case -5: // NM_CLICK / NM_RCLICK
                if (slice?.Grid == true)
                {
                    var action = (ListNotification*)l; var hit = new HitInfo { Point = action->Point };
                    if ((int)SendMessageW(list, LvHit, 0, (nint)(&hit)) >= 0 && chosen.Has(hit.Item)) SelectCell(hit.Item, hit.Sub - 1);
                }
                return 0;
            case -3: EnterRow(); return 0;
            case CustomDraw: return CustomDrawList((ListDraw*)l);
        }
        return null;
    }
    private nint CustomDrawList(ListDraw* cd)
    {
        if (cd->Draw.Stage == 0x10001 && slice?.Grid != true && Win32Theme.ListSelection(list, cd->Draw.Item, ref cd->Draw.State, ref cd->Color, ref cd->Background)) return 2;
        if (cd->Draw.Stage is 1 or 0x10001) return 0x20; // prepaint -> notify items -> notify subitems
        if (cd->Draw.Stage != 0x30001 || (uint)cd->Sub >= columns.Length) return 0;
        int i = (int)cd->Draw.Item, sub = cd->Sub; var key = columns[sub].Key;
        var row = ItemAt(i, Math.Max(0, sub - 1)); var dc = cd->Draw.Dc;
        bool grid = slice?.Grid == true;
        bool selected = chosen.Has(i);
        uint ink = Win32Theme.Text;
        if (row is not null && (key is VarColumn.Value or VarColumn.Locked or VarColumn.Grid))
        {
            if (row.Locks > 0) ink = Win32Theme.Locked;
            else if (key != VarColumn.Locked && row.Changed >= 0 && Environment.TickCount64 - row.Changed < 3000) ink = Win32Theme.Warning;
        }
        cd->Color = ink;
        bool manual = grid && selected || !grid && !selected && key == VarColumn.Parallel && row is not null && (row.Original is not null || row.Translation is not null);
        if (!manual || !cache.TryGetValue(i, out var line)) return 0;
        var rect = new Rect { Top = sub, Left = 0 }; SendMessageW(list, Lv + 56, i, (nint)(&rect));
        // For subitem zero GETSUBITEMRECT returns the entire row. Use the header's actual, scroll-adjusted bounds.
        var headerRect = new Rect(); SendMessageW(SendMessageW(list, LvHeader, 0, 0), 0x1207, sub, (nint)(&headerRect));
        rect.Right = rect.Left + headerRect.Right - headerRect.Left;
        bool active = grid && sub == gridColumn + 1;
        FillRect(dc, ref rect, active ? Win32Theme.BrushSelection : Win32Theme.BrushSurface);
        rect.Left += E(6); rect.Right -= E(3); SetBkMode(dc, 1);
        string text = CellText(line, sub);
        if (key == VarColumn.Parallel && row is not null)
        {
            string prefix = Ui[row.Original is not null ? UiText.VarOriginalPrefix : UiText.VarTranslationPrefix];
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                var old = SelectObject(dc, editorSmall); SetTextColor(dc, Win32Theme.MutedText); DrawTextW(dc, prefix, -1, ref rect, 0x824);
                rect.Left += Measure(prefix, editorSmall); SelectObject(dc, old); text = text[prefix.Length..];
            }
        }
        SetTextColor(dc, active ? Win32Theme.SelectionText : ink); DrawTextW(dc, text, -1, ref rect, key == VarColumn.Locked ? 0x8825u : 0x8824u); return 4; // CDRF_SKIPDEFAULT
    }
    private void DrawCategory(DrawItem* d)
    {
        var r = d->Rect; bool selected = (d->State & 1) != 0; var dc = d->Dc;
        FillRect(dc, ref r, selected ? Win32Theme.BrushSelection : Win32Theme.BrushSurface);
        if (d->Item > 10) return;
        r.Left += E(8); r.Right -= E(8);
        if (d->Item == 8) { r.Top = (r.Top + r.Bottom) / 2; r.Bottom = r.Top + 1; FillRect(dc, ref r, Win32Theme.BrushBorder); return; }
        var cat = CategoryAt((int)d->Item); string label = VariableLabels.Category(Ui, cat);
        SetBkMode(dc, 1); SetTextColor(dc, selected ? Win32Theme.SelectionText : Win32Theme.Text); DrawTextW(dc, label, -1, ref r, 0x824);
        if (slice?.Counts[(int)cat] is { } count)
        {
            var text = browser.Filtered ? $"{count.Matches}/{count.Total}" : count.Total.ToString(CultureInfo.InvariantCulture);
            SetTextColor(dc, selected ? Win32Theme.SelectionText : Win32Theme.MutedText); DrawTextW(dc, text, -1, ref r, 0x826);
        }
    }
}
