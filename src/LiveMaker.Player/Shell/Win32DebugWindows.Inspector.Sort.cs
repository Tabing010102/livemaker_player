using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private bool IsSortedColumn(int col) => columns[col].Key == browser.Sort && (browser.Sort != VarColumn.Grid || browser.SortCell == col - 1);
    private void SortColumn(int col, bool descending)
    {
        var q = col < 0 ? browser.DefaultOrder() : browser with { Sort = columns[col].Key, SortCell = columns[col].Key == VarColumn.Grid ? col - 1 : 0, Descending = descending };
        if (q != browser) Navigate(q, CapturePosition() with { Query = q });
    }

    // The header is a child of the list, not of the editor. Route only its mouse context gesture;
    // keyboard WM_CONTEXTMENU (-1) on the focused list still belongs to the selected row.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SortHeaderProc(nint h, uint msg, nuint w, nint l, nuint id, nuint data)
    {
        if (current is { } ui)
        {
            if (msg == 0x204) return 0; // WM_RBUTTONDOWN
            if (msg == 0x205) // WM_RBUTTONUP, client coordinates
            {
                var point = new Pair { A = (short)l, B = (short)(l >> 16) }; ClientToScreen(h, ref point);
                l = (point.A & 0xffff) | (point.B << 16);
                return SendMessageW(ui.editor, WmContextMenu, h, l);
            }
            if (msg == WmContextMenu && l != -1) return SendMessageW(ui.editor, msg, h, l);
        }
        return DefSubclassProc(h, msg, w, l);
    }

    // Off-monitor tests inspect the real HMENU without letting Windows clamp a popup onto the user's desktop.
    internal Func<nint, int>? PickOffscreenSort { get; init; }
    private void HeaderMenu(nint point)
    {
        var menu = CreatePopupMenu(); if (menu == 0) return;
        try
        {
            var order = new int[columns.Length]; fixed (int* p = order) SendMessageW(list, Lv + 59, order.Length, (nint)p);
            int active = Array.FindIndex(order, IsSortedColumn); int ascending = columns.Length + 1, descending = ascending + 1, reset = descending + 1;
            foreach (int col in order)
            {
                AppendMenuW(menu, 0, (nuint)(col + 1), Ui.Format(UiText.VarSortBy, columns[col].Caption.Replace("&", "&&", StringComparison.Ordinal)));
                if (IsSortedColumn(col)) Radio(col + 1);
            }
            AppendMenuW(menu, CSeparator, 0, null);
            AppendMenuW(menu, active < 0 ? CDisabled : 0, (nuint)ascending, Ui[UiText.VarAscending]);
            AppendMenuW(menu, active < 0 ? CDisabled : 0, (nuint)descending, Ui[UiText.VarDescending]);
            if (active >= 0) Radio(browser.Descending ? descending : ascending);
            AppendMenuW(menu, CSeparator, 0, null); AppendMenuW(menu, 0, (nuint)reset, Ui[UiText.VarDefaultOrder]);
            int chosen = snapshotMode && PickOffscreenSort is { } inspect ? inspect(menu) : TrackPopupMenu(menu, 0x182, (short)point, (short)(point >> 16), 0, editor, 0);
            if (chosen > 0 && chosen <= columns.Length) SortColumn(chosen - 1, false);
            else if (chosen == reset) SortColumn(-1, false);
            else if (active >= 0 && (chosen == ascending || chosen == descending)) SortColumn(order[active], chosen == descending);

            void Radio(int id) => CheckMenuRadioItem(menu, (uint)id, (uint)id, (uint)id, 0);
        }
        finally { DestroyMenu(menu); }
    }
}
