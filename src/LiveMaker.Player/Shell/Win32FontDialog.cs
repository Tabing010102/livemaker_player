using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;

namespace LiveMaker.Player.Shell;

/// <summary>Modeless Unicode window. Only its hidden owner shares its input queue; all game mutations are queued.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class Win32FontDialog : IFontDialog
{
    private enum Request { Show, Relabel, Raise, Hide, Shutdown }
    private readonly ConcurrentQueue<(Request Action, FontDialogModel? Model)> requests = new();
    private readonly ConcurrentQueue<FontDialogEvent> events;
    private readonly nint game;
    private readonly bool activate;
    private readonly Thread thread;
    private readonly string className = "LiveMaker.FontDialog." + Guid.NewGuid().ToString("N");
    private readonly ManualResetEventSlim ready = new();
    private Exception? failure;
    [ThreadStatic] private static Win32FontDialog? current;
    private nint owner, window, instance, search, filter, list, count, previewLabel, preview, live, restore, ok, cancel;
    private nint sizeLabel, sizeEdit, spin, percent;
    private int sizePercent, wheelRemainder;
    private bool settingSize;
    private int dpi = 96, selection;
    private long themeVersion;
    private FontDialogModel? model;
    private ConsoleLocale ui = new(false);
    private int[] visibleRows = [];
    private bool noMatches, rebuilding;
    internal nint Handle => window;

    internal static Func<ConcurrentQueue<FontDialogEvent>, IFontDialog> ForWindow(nint hwnd) => events => new Win32FontDialog(hwnd, events);

    internal Win32FontDialog(nint game, ConcurrentQueue<FontDialogEvent> events, bool activate = true)
    {
        this.game = game; this.events = events; this.activate = activate;
        thread = new(Run) { Name = "LiveMaker font dialog", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); ready.Wait();
        if (failure is not null) { thread.Join(); ready.Dispose(); throw new InvalidOperationException(failure.Message, failure); }
    }
    public void Show(FontDialogModel model) => Post(Request.Show, model);
    public void Relabel(FontDialogModel model) => Post(Request.Relabel, model);
    public void Raise() => Post(Request.Raise);
    public void Hide() => Post(Request.Hide);
    public void Dispose() { Post(Request.Shutdown); thread.Join(); ready.Dispose(); }
    private void Post(Request action, FontDialogModel? snapshot = null)
    { requests.Enqueue((action, snapshot)); PostMessageW(window, Wake, 0, 0); }

    private void Run()
    {
        bool registered = false;
        try
        {
            current = this; SetThreadDpiAwarenessContext(-4); // per-monitor v2 even when embedded in a test host
            instance = GetModuleHandleW(null);
            fixed (char* name = className)
            {
                var cls = new WindowClass { Name = name, Procedure = &Proc, Instance = instance, Background = 16, Cursor = LoadCursorW(0, 32512) };
                if (RegisterClassW(ref cls) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            registered = true;
            Win32Theme.Prepare();
            owner = Checked(CreateWindowExW(0, className, "", 0x80000000, 0, 0, 0, 0, 0, 0, instance, 0));
            Rect anchor = default;
            if (game != 0) GetWindowRect(game, out anchor);
            int x = activate ? anchor.Left : -20000, y = activate ? anchor.Top : 0;
            window = Checked(CreateWindowExW(0, className, "", TopStyle, x, y, 1, 1, owner, 0, instance, 0));
            dpi = (int)GetDpiForWindow(window);
            var size = OuterSize(520, 652);
            if (activate) { x += (anchor.Right - x - size.X) / 2; y += (anchor.Bottom - y - size.Y) / 2; }
            SetWindowPos(window, 0, x, y, size.X, size.Y, 0x14); // NOZORDER | NOACTIVATE
            using var watch = new Win32Theme.Watch(window);
            CreateControls(); Win32Theme.RefreshIfChanged(window, ref themeVersion); ready.Set();
            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                Win32Theme.RefreshIfChanged(window, ref themeVersion);
                // Intercept before comctl32's buddy subclass applies the system wheel-lines multiplier.
                if (model is not null && msg.Id == 0x20a && (msg.Window == sizeEdit || msg.Window == spin)) { SizeWheel(msg.W); continue; }
                if (model is not null && msg.Id is >= 0x100 and <= 0x109)
                {
                    if (PreTranslate(ref msg)) continue;
                    if (IsDialogMessageW(window, ref msg)) continue;
                }
                TranslateMessage(ref msg); DispatchMessageW(ref msg);
            }
        }
        catch (Exception e) { failure = e; SendEvent(FontDialogAction.Failed, e.Message); }
        finally
        {
            ready.Set();
            if (window != 0) { CloseView(); Win32Theme.ReleaseClassBrush(window); DestroyWindow(window); }
            if (owner != 0) DestroyWindow(owner);
            if (registered) UnregisterClassW(className, instance);
            current = null;
        }
    }

    private void CreateControls()
    {
        search = Control(SearchId, "EDIT", Tab | 0x80, 0x200); // ES_AUTOHSCROLL, WS_EX_CLIENTEDGE
        filter = Control(FilterId, "BUTTON", Tab | 3); count = Control(CountId, "STATIC", 2 | 0x200); // right, SS_CENTERIMAGE
        list = Control(ListId, "LISTBOX", Tab | 0x200000 | 0x20 | 0x100 | 1, 0x200); // VSCROLL, OWNERDRAWVARIABLE, NOINTEGRALHEIGHT, NOTIFY
        if (!SetWindowSubclass(list, &ListProc, 1, 0)) throw new Win32Exception("Could not subclass the font list.");
        previewLabel = Control(PreviewLabelId, "STATIC", 0x200); preview = Control(PreviewId, "STATIC", 0xd); // SS_OWNERDRAW
        live = Control(LiveId, "BUTTON", Tab | 3);
        CommonControls controls = new() { Size = sizeof(CommonControls), Classes = 0x10 }; // ICC_UPDOWN_CLASS
        if (!InitCommonControlsEx(ref controls)) throw new Win32Exception("Could not initialize the text size spinner.");
        sizeLabel = Control(ScaleLabelId, "STATIC", 0x200);
        sizeEdit = Control(ScaleId, "EDIT", Tab | 0x2000 | 2, 0x200); // ES_NUMBER | ES_RIGHT
        spin = Control(SpinId, "msctls_updown32", 0x1a6); // BUDDYINT | ALIGNRIGHT | ARROWKEYS | HOTTRACK | NOTHOUSANDS
        SendMessageW(spin, SetRange32, 50, 200);
        SendMessageW(spin, SetBuddy, sizeEdit, 0);
        var accel = new UpDownAccel { Increment = 5 }; SendMessageW(spin, SetAccel, 1, (nint)(&accel));
        if (!SetWindowSubclass(sizeEdit, &SizeProc, 1, 0) || !SetWindowSubclass(spin, &SizeProc, 1, 0)) throw new Win32Exception("Could not initialize text size input.");
        percent = Control(PercentId, "STATIC", 0x200); SetWindowTextW(percent, "%");
        restore = Control(RestoreId, "BUTTON", Tab);
        ok = Control(OkId, "BUTTON", Tab | 1); cancel = Control(CancelId, "BUTTON", Tab);
    }
    private nint Control(int id, string cls, uint style, uint ex = 0) => Checked(CreateWindowExW(ex, cls, "", Child | Visible | style,
        0, 0, 1, 1, window, id, instance, 0));
    private static nint Checked(nint handle) => handle != 0 ? handle : throw new Win32Exception(Marshal.GetLastWin32Error());

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Proc(nint hwnd, uint msg, nuint w, nint l)
    {
        if (current is { } dlg && hwnd == dlg.window)
        {
            try { if (dlg.MessageForWindow(msg, w, l) is { } result) return result; }
            catch (Exception e) { dlg.SendEvent(FontDialogAction.Failed, e.Message); dlg.CloseView(); }
        }
        return DefWindowProcW(hwnd, msg, w, l);
    }
    private nint? MessageForWindow(uint msg, nuint w, nint l)
    {
        switch (msg)
        {
            case Win32Theme.RefreshMessage: Win32Theme.RefreshIfChanged(window, ref themeVersion); return 0;
            case Wake:
                while (requests.TryDequeue(out var r)) switch (r.Action)
                {
                    case Request.Show: OpenView(r.Model!); break;
                    case Request.Relabel when model?.Session == r.Model!.Session:
                        model = r.Model; Labels(); Rebuild(); Layout(); break;
                    case Request.Raise: if (model is not null && activate) SetForegroundWindow(window); break;
                    case Request.Hide: CloseView(); break;
                    case Request.Shutdown: PostQuitMessage(0); return 0;
                }
                return 0;
            case WmClose: Finish(FontDialogAction.Cancel); return 0;
            case WmMinMax: ((MinMax*)l)->MinTrack = OuterSize(420, 472); return 0;
            case WmDpi:
                dpi = (int)(w & 0xffff); var suggested = *(Rect*)l;
                if (model is not null) RecreateFonts();
                SetWindowPos(window, 0, suggested.Left, suggested.Top, suggested.Right - suggested.Left, suggested.Bottom - suggested.Top, 0x14);
                if (model is not null) { Layout(); Rebuild(center: true); }
                return 0;
            case WmSize: if (model is not null) Layout(); return 0;
            case WmMeasure when w == ListId:
                var measure = (MeasureItem*)l;
                measure->Height = (uint)RowHeight((int)measure->Data); return 1;
            case WmDraw when model is not null: Draw(*(DrawItem*)l); return 1;
            case WmTimer when model is not null:
                KillTimer(window, w);
                if (w == SearchTimer) Rebuild();
                if (w == ScaleTimer) ApplySizeInput();
                if (w == PreviewTimer && IsChecked(live)) SendEvent(FontDialogAction.Preview, model.Rows[selection].Value);
                return 0;
            case WmCommand when model is not null:
                Command((int)(w & 0xffff), (int)((w >> 16) & 0xffff)); return 0;
            case 0x4e when model is not null && l != 0 && ((UpDownNotification*)l)->Header.Control == spin && ((UpDownNotification*)l)->Header.Code == -722: // UDN_DELTAPOS
                ApplySizeInput(); SetSize(sizePercent + ((UpDownNotification*)l)->Delta); return 1;
        }
        return Win32Theme.HandleWindowMessage(window, msg, w, l);
    }
    private void OpenView(FontDialogModel snapshot)
    {
        model = snapshot; selection = snapshot.Current; rebuilding = true; wheelRemainder = 0;
        RecreateFonts(); SetWindowTextW(search, ""); SendMessageW(filter, BmSetCheck, 1, 0); SendMessageW(live, BmSetCheck, 1, 0);
        SetSize(snapshot.Scale);
        Labels(); rebuilding = false; Layout(); Rebuild(center: true);
        ShowWindow(window, activate ? 5 : 4); // SW_SHOW / SW_SHOWNOACTIVATE
        if (activate) { SetForegroundWindow(window); SetFocus(list); }
    }
    private void Labels()
    {
        ui = new(model!.Chinese); SetWindowTextW(window, ui[UiText.ChooseFont]); SendText(search, EmCue, 1, ui[UiText.FontSearch]);
        SetWindowTextW(filter, ui[model.FilterLabel]); SetWindowTextW(previewLabel, ui[UiText.FontPreview]); SetWindowTextW(live, ui[UiText.FontLive]);
        SetWindowTextW(sizeLabel, ui[UiText.SizeLabel]);
        SetWindowTextW(restore, ui[UiText.FontRestore]); SetWindowTextW(ok, ui[UiText.FontOk]); SetWindowTextW(cancel, ui[UiText.FontCancel]);
    }
    private void CloseView()
    {
        KillTimer(window, SearchTimer); KillTimer(window, PreviewTimer); KillTimer(window, ScaleTimer); ShowWindow(window, 0);
        model = null; visibleRows = []; DropFonts();
    }
    private void SendEvent(FontDialogAction action, string? value = null)
    { if (model is not null) events.Enqueue(new(model.Session, action, value, sizePercent)); }
    private void Finish(FontDialogAction action)
    {
        if (model is null) return;
        if (action == FontDialogAction.Commit) ApplySizeInput();
        SendEvent(action, action == FontDialogAction.Commit ? model.Rows[selection].Value : null);
        CloseView();
    }
    private static bool IsChecked(nint handle) => SendMessageW(handle, BmGetCheck, 0, 0) == 1;
    private int Scale(int n) => (int)Math.Round(n * dpi / 96d);
    private Point OuterSize(int width, int height)
    {
        var r = new Rect(0, 0, Scale(width), Scale(height)); AdjustWindowRectExForDpi(ref r, TopStyle, false, 0, (uint)dpi);
        return new() { X = r.Right - r.Left, Y = r.Bottom - r.Top };
    }
    private int RowHeight(int index) => Scale(model is not null && (uint)index < model.Rows.Length && model.Rows[index].Header ? 26 : 44);
    private static string Text(nint handle)
    {
        int length = GetWindowTextLengthW(handle); if (length == 0) return "";
        var chars = new char[length + 1]; fixed (char* p = chars) return new(p, 0, GetWindowTextW(handle, p, chars.Length));
    }

    private void Layout()
    {
        GetClientRect(window, out var rect); int pad = Scale(10), gap = Scale(6), width = rect.Right - 2 * pad;
        int inputH = Scale(26), checkH = Scale(22), buttonH = Scale(28), previewH = Scale(104), labelH = Scale(20);
        int filterY = pad + inputH + gap, listY = filterY + checkH + gap, buttonsY = rect.Bottom - pad - buttonH,
            sizeY = buttonsY - gap - inputH, liveY = sizeY - gap - checkH, previewY = liveY - gap - previewH, labelY = previewY - gap - labelH;
        nint dc = GetDC(window);
        try
        {
            int ButtonWidth(nint hwnd) => Math.Max(Scale(80), Width(dc, uiFont, Text(hwnd).Replace("&", "", StringComparison.Ordinal)) + Scale(24));
            int cw = ButtonWidth(cancel), ow = ButtonWidth(ok), dw = ButtonWidth(restore);
            int countW = Width(dc, uiFont, Text(count)) + Scale(2);
            Place(search, pad, pad, width, inputH); Place(filter, pad, filterY, width - countW - gap, checkH);
            Place(count, rect.Right - pad - countW, filterY, countW, checkH);
            Place(list, pad, listY, width, labelY - gap - listY); Place(previewLabel, pad, labelY, width, labelH);
            Place(preview, pad, previewY, width, previewH); Place(live, pad, liveY, width, checkH);
            int labelW = Width(dc, uiFont, Text(sizeLabel).Replace("&", "", StringComparison.Ordinal)), editX = pad + labelW + gap;
            Place(sizeLabel, pad, sizeY, labelW, inputH);
            int spinWidth = GetSystemMetricsForDpi(2, (uint)dpi); // SM_CXVSCROLL, the themed up-down width
            Place(sizeEdit, editX, sizeY, Scale(64) - spinWidth + 1, inputH);
            Place(spin, editX + Scale(64) - spinWidth, sizeY, spinWidth, inputH);
            Place(percent, editX + Scale(64) + gap, sizeY, Scale(24), inputH);
            Place(restore, pad, buttonsY, dw, buttonH); Place(ok, rect.Right - pad - cw - gap - ow, buttonsY, ow, buttonH);
            Place(cancel, rect.Right - pad - cw, buttonsY, cw, buttonH);
        }
        finally { ReleaseDC(window, dc); }
        static void Place(nint hwnd, int x, int y, int w, int h) => MoveWindow(hwnd, x, y, Math.Max(1, w), Math.Max(1, h), true);
    }

    private void Rebuild(bool center = false)
    {
        if (model is null) return;
        rebuilding = true; SendMessageW(list, WmRedraw, 0, 0);
        int before = selection;
        try
        {
            visibleRows = model.Filter(Text(search), IsChecked(filter), out noMatches);
            SendMessageW(list, LbReset, 0, 0);
            foreach (int index in visibleRows) SendMessageW(list, LbAdd, 0, index);
            if (!visibleRows.Contains(selection)) selection = visibleRows.First(i => !model.Rows[i].Header);
            int selected = Array.IndexOf(visibleRows, selection); SendMessageW(list, LbSelect, selected, 0);
            if (center)
            {
                GetClientRect(list, out var rect); int top = selected, height = RowHeight(selection) / 2;
                while (top > 0 && height < rect.Bottom / 2) height += RowHeight(visibleRows[--top]);
                SendMessageW(list, LbSetTop, top, 0);
            }
            SetWindowTextW(count, string.Format(CultureInfo.InvariantCulture, ui[UiText.FontCount],
                visibleRows.Count(i => !model.Rows[i].Header), model.Rows.Count(r => !r.Header)));
        }
        finally { rebuilding = false; SendMessageW(list, WmRedraw, 1, 0); }
        Layout(); InvalidateRect(list, 0, true); InvalidateRect(preview, 0, true);
        if (selection != before) SelectionChanged();
    }
    private void Command(int id, int notification)
    {
        if (rebuilding) return;
        switch (id)
        {
            case SearchId when notification == 0x300: SetTimer(window, SearchTimer, 150, 0); break; // EN_CHANGE
            case ScaleId when notification == 0x300 && !settingSize: SetTimer(window, ScaleTimer, 300, 0); break;
            case ScaleId when notification == 0x200: ApplySizeInput(); break; // EN_KILLFOCUS
            case FilterId when notification == 0: Rebuild(); break;
            case LiveId when notification == 0:
                KillTimer(window, PreviewTimer);
                if (IsChecked(live)) SelectionChanged(); else SendEvent(FontDialogAction.RevertPreview);
                break;
            case RestoreId when notification == 0:
                int row = Array.FindIndex(model!.Rows, r => !r.Header && r.Value is null);
                if (!model.Filter(Text(search), IsChecked(filter), out _).Contains(row)) SetWindowTextW(search, "");
                KillTimer(window, SearchTimer); Rebuild();
                SelectRow(Array.IndexOf(visibleRows, row)); SetSize(100); break;
            case ListId when notification == 1: SelectRow((int)SendMessageW(list, LbSelection, 0, 0)); break;
            case OkId: Finish(FontDialogAction.Commit); break;
            case CancelId: Finish(FontDialogAction.Cancel); break;
        }
    }
    private void SelectRow(int visibleIndex)
    {
        if (model is null || (uint)visibleIndex >= visibleRows.Length) return;
        int index = visibleRows[visibleIndex];
        if (model.Rows[index].Header) { SendMessageW(list, LbSelect, Array.IndexOf(visibleRows, selection), 0); return; }
        SendMessageW(list, LbSelect, visibleIndex, 0);
        if (selection == index) return;
        selection = index; SelectionChanged();
    }
    private void SelectionChanged()
    {
        InvalidateRect(preview, 0, false);
        if (IsChecked(live)) SetTimer(window, PreviewTimer, 200, 0);
    }

    private void ApplySizeInput()
    {
        string input = Text(sizeEdit);
        // Accumulate only up to the upper bound, so even very long pasted numeric input clamps.
        int n = 0;
        foreach (char c in input) { if (!char.IsAsciiDigit(c)) { SetSize(sizePercent); return; } n = Math.Min(200, n * 10 + c - '0'); }
        SetSize(input.Length == 0 ? sizePercent : n);
    }
    private void SetSize(int value)
    {
        KillTimer(window, ScaleTimer);
        int n = Math.Clamp(value, 50, 200); bool changed = n != sizePercent; sizePercent = n;
        settingSize = true;
        try
        {
            string normalized = n.ToString(CultureInfo.InvariantCulture);
            if (changed || Text(sizeEdit) != normalized) { SendMessageW(spin, SetPos32, 0, n); SetWindowTextW(sizeEdit, normalized); }
        }
        finally { settingSize = false; }
        if (changed && !rebuilding && IsChecked(live)) SetTimer(window, PreviewTimer, 200, 0);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SizeProc(nint hwnd, uint msg, nuint w, nint l, nuint id, nuint data)
    {
        if (msg == 0x20a && current is { model: not null } d) // WM_MOUSEWHEEL
        { d.SizeWheel(w); return 0; }
        return DefSubclassProc(hwnd, msg, w, l);
    }
    private void SizeWheel(nuint w)
    {
        wheelRemainder += (short)(w >> 16); int ticks = wheelRemainder / 120; wheelRemainder %= 120;
        if (ticks != 0) { ApplySizeInput(); SetSize(sizePercent + ticks * 5); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint ListProc(nint hwnd, uint msg, nuint w, nint l, nuint id, nuint data)
    {
        // Native LISTBOX selects the last item when clicking the empty area below it. Hit-test the actual item rectangle.
        if (current is { model: not null } d && msg is 0x201 or 0x203) // WM_LBUTTONDOWN / DBLCLK
        {
            int hit = (int)SendMessageW(hwnd, LbFromPoint, 0, l), i = hit & 0xffff;
            if ((hit >> 16) == 0 && (uint)i < d.visibleRows.Length && !d.model.Rows[d.visibleRows[i]].Header)
            {
                Rect r; SendMessageW(hwnd, LbItemRect, i, (nint)(&r)); int y = (short)((long)l >> 16);
                if (y >= r.Top && y < r.Bottom)
                {
                    if (d.activate) SetFocus(hwnd);
                    d.SelectRow(i); if (msg == 0x203) d.Finish(FontDialogAction.Commit);
                }
            }
            return 0;
        }
        var result = DefSubclassProc(hwnd, msg, w, l);
        if (current is { model: not null, noMatches: true, rebuilding: false } dlg && msg is 0xf or 0x318) // PAINT / PRINTCLIENT
        {
            nint dc = w != 0 ? (nint)w : GetDC(hwnd);
            if (dc != 0)
            {
                int saved = SaveDC(dc);
                try
                {
                    GetClientRect(hwnd, out var area); Rect last;
                    if (SendMessageW(hwnd, LbItemRect, dlg.visibleRows.Length - 1, (nint)(&last)) != -1) area.Top = Math.Max(area.Top, last.Bottom);
                    FillRect(dc, ref area, Win32Theme.BrushSurface);
                    SetBkMode(dc, 1); Write(dc, dlg.uiFont, dlg.ui[UiText.FontEmpty], area, Win32Theme.MutedText, 1);
                }
                finally { RestoreDC(dc, saved); if (w == 0) ReleaseDC(hwnd, dc); }
            }
        }
        return result;
    }
    private bool PreTranslate(ref Message msg)
    {
        if (msg.Id is not (0x100 or 0x104)) return false;
        int key = (int)msg.W;
        if (key is 9 or 13 or 27 or >= 0x21 and <= 0x28)
        {
            nint context = ImmGetContext(msg.Window); bool composing = false;
            if (context != 0) { try { composing = ImmGetCompositionStringW(context, 8, 0, 0) > 0; } finally { ImmReleaseContext(msg.Window, context); } }
            if (composing) { TranslateMessage(ref msg); DispatchMessageW(ref msg); return true; }
        }
        switch (key)
        {
            case 13: Finish(FontDialogAction.Commit); return true;
            case 27 or 0x77: Finish(FontDialogAction.Cancel); return true;
            case 0x76: Finish(FontDialogAction.NextLanguage); return true;
            case 0x78: Finish(FontDialogAction.Reload); return true;
            case 'F' when GetKeyState(0x11) < 0:
            case 'S' when msg.Id == 0x104: if (activate) SetFocus(search); return true;
            case 0x28 when msg.Window == search:
                KillTimer(window, SearchTimer); Rebuild(); if (activate) SetFocus(list);
                SelectRow(Array.FindIndex(visibleRows, i => !model!.Rows[i].Header)); return true;
        }
        if (msg.Window != list || key is not (0x26 or 0x28 or 0x21 or 0x22 or 0x24 or 0x23)) return false;
        int pos = Array.IndexOf(visibleRows, selection), direction = key is 0x26 or 0x21 or 0x23 ? -1 : 1;
        if (key == 0x24) pos = 0; else if (key == 0x23) pos = visibleRows.Length - 1;
        else if (key is 0x21 or 0x22)
        {
            GetClientRect(list, out var rect); int moved = 0;
            while ((uint)(pos + direction) < visibleRows.Length && moved < rect.Bottom - RowHeight(selection))
                moved += RowHeight(visibleRows[pos += direction]);
        }
        else pos += direction;
        while ((uint)pos < visibleRows.Length && model!.Rows[visibleRows[pos]].Header) pos += direction;
        if ((uint)pos < visibleRows.Length) SelectRow(pos);
        else if (key is 0x21 or 0x22) SelectRow(direction < 0 ? Array.FindIndex(visibleRows, i => !model!.Rows[i].Header) : visibleRows.Length - 1);
        return true;
    }
}
