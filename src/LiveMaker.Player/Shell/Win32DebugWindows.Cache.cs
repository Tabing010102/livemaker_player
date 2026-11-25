using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    /// <summary>The cache editor has its own STA and no cross-thread owner. Its only game port is the F3 queue.</summary>
    internal sealed class CacheDialog : IDisposable
    {
        internal const int PresetId = 90, NeverId = 91, RestoreId = 92, ErrorId = 93, FirstEdit = 100, FirstCurrent = 130, FirstPinned = 140;
        private const uint Open = 0x8058, Stop = 0x8059, Style = 0xc80000, ExStyle = 0x80; // WS_CAPTION | SYSMENU, WS_EX_TOOLWINDOW
        private const uint SetBuddy = 0x469, SetAccel = 0x46b, SetRange32 = 0x46f, SetPos32 = 0x471;
        private const int Width = 560, Height = 366, Idle = CacheDialogModel.Idle;
        private readonly DebugCommandQueue port;
        private readonly PlayerLog log;
        private readonly nint anchor;
        private readonly bool activate;
        private readonly Thread thread;
        private readonly ManualResetEventSlim ready = new();
        private readonly string className = "LiveMaker.Cache." + Guid.NewGuid().ToString("N");
        [ThreadStatic] private static CacheDialog? self;
        private Exception? startupError;
        private CacheDialogSnapshot? opening, usage;
        private CacheDialogModel? draft;
        private Task<CacheDialogSnapshot>? refresh;
        private Task<DebugReply>? commit;
        private long nextRefresh;
        private int errorRow = -1;
        private bool updating, chinese;
        private ConsoleLocale Ui => port.Locale;
        private uint dpi = 96;
        private nint hwnd, instance, uiFont, presetLabel, preset, unit, never, note, error, restore, ok, cancel;
        private readonly nint[] labels = new nint[5], edits = new nint[5], spins = new nint[5], headers = new nint[3], currentBytes = new nint[4], pinnedBytes = new nint[4];
        private readonly List<nint> children = [];
        internal nint Handle => hwnd;

        internal CacheDialog(DebugCommandQueue port, PlayerLog log, nint anchor, bool activate)
        {
            this.port = port; this.log = log; this.anchor = anchor; this.activate = activate;
            thread = new(Run) { Name = "LiveMaker cache settings", IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); ready.Wait();
            if (startupError is not null) { thread.Join(); ready.Dispose(); throw new InvalidOperationException(startupError.Message, startupError); }
        }
        internal void Show(CacheDialogSnapshot snapshot) { Interlocked.Exchange(ref opening, snapshot); PostMessageW(hwnd, Open, 0, 0); }
        public void Dispose() { PostMessageW(hwnd, Stop, 0, 0); thread.Join(); ready.Dispose(); }

        private void Run()
        {
            bool registered = false;
            try
            {
                self = this; SetThreadDpiAwarenessContext(-4); instance = GetModuleHandleW(null);
                fixed (char* n = className)
                {
                    var cls = new WindowClass { Name = n, Procedure = &Proc, Instance = instance, Background = 16, Cursor = LoadCursorW(0, 32512) };
                    if (RegisterClassW(ref cls) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                registered = true;
                Rect at = default;
                if (activate) GetWindowRect(anchor, out at);
                hwnd = Checked(CreateWindowExW(ExStyle, className, "", Style, activate ? at.Left : -20000, activate ? at.Top : 0, 1, 1, 0, 0, instance, 0));
                dpi = GetDpiForWindow(hwnd); var outer = OuterSize();
                int x = activate ? at.Left + (at.Right - at.Left - outer.A) / 2 : -20000, y = activate ? at.Top + (at.Bottom - at.Top - outer.B) / 2 : 0;
                SetWindowPos(hwnd, 0, x, y, outer.A, outer.B, CNoZOrder | CNoActivate);
                CreateControls(); RecreateFont(); ready.Set();
                while (GetMessageW(out var msg, 0, 0, 0) > 0)
                {
                    if (draft is not null && msg.Id is >= 0x100 and <= 0x109 && (PreTranslate(ref msg) || IsDialogMessageW(hwnd, ref msg))) continue;
                    DispatchNormally(ref msg);
                }
            }
            catch (Exception e) { startupError = e; log.Write(LogLevel.Error, LogSource.Console, Ui.Format(UiText.Failure, e.Message)); }
            finally
            {
                ready.Set(); if (hwnd != 0) DestroyWindow(hwnd); if (uiFont != 0) DeleteObject(uiFont);
                if (registered) UnregisterClassW(className, instance); self = null;
            }
        }
        private bool PreTranslate(ref Message msg)
        {
            if (msg.Id is not (KeyDown or 0x104)) return false;
            if (msg.W is 9 or 13 or 27 or >= 0x25 and <= 0x28 && Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
            if (msg.W == 13) { Apply(); return true; }
            if (msg.W == 27) { Hide(); return true; }
            return false;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static nint Proc(nint h, uint msg, nuint w, nint l)
        {
            if (self is { } d && h == d.hwnd)
            {
                try { if (d.MessageForWindow(msg, w, l) is { } result) return result; }
                catch (Exception e) { d.log.Write(LogLevel.Error, LogSource.Console, d.Ui.Format(UiText.Failure, e.Message)); }
            }
            return DefWindowProcW(h, msg, w, l);
        }
        private nint? MessageForWindow(uint msg, nuint w, nint l)
        {
            switch (msg)
            {
                case Open:
                    if (Interlocked.Exchange(ref opening, null) is not { } snapshot) return 0;
                    if (draft is null)
                    {
                        usage = snapshot; draft = new(snapshot); errorRow = -1; Labels(); Fill(); Usage(); Layout();
                        nextRefresh = Environment.TickCount64 + 1000; SetTimer(hwnd, 1, 100, 0);
                        ShowWindow(hwnd, activate ? 5 : 4);
                        if (activate) { SetForegroundWindow(hwnd); SetFocus(preset); }
                    }
                    else if (activate) SetForegroundWindow(hwnd);
                    return 0;
                case Stop: PostQuitMessage(0); return 0;
                case Close: Hide(); return 0;
                case Timer: Tick(); return 0;
                case 0x24: ((CMinMax*)l)->MinTrack = ((CMinMax*)l)->MaxTrack = OuterSize(); return 0;
                case 0x2e0:
                    dpi = (uint)w & 0xffff; var r = *(Rect*)l; RecreateFont();
                    SetWindowPos(hwnd, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, CNoZOrder | CNoActivate); Layout(); return 0;
                case Command when draft is not null && !updating: CommandFor((int)(w & 0xffff), (int)(w >> 16)); return 0;
                case WmNotify when l != 0 && draft is not null && ((SpinChange*)l)->Header.Code == -722: // UDN_DELTAPOS
                    var change = (SpinChange*)l; int row = Array.IndexOf(spins, change->Header.From);
                    if (row < 0) break;
                    int min = row == Idle ? 5 : 0, max = row == Idle ? 3600 : 4096;
                    int.TryParse(Text(edits[row]), NumberStyles.None, CultureInfo.InvariantCulture, out int value);
                    int n = Math.Clamp(Math.Clamp(value, min, max) + Math.Sign(change->Delta) * (row == Idle ? 5 : 16), min, max);
                    SendMessageW(spins[row], SetPos32, 0, n); return 1;
                case 0x138 when l == error || l == note || Array.IndexOf(currentBytes, l) >= 0 || Array.IndexOf(pinnedBytes, l) >= 0:
                    SetTextColor((nint)w, l == error ? Rgb(196, 43, 28) : (int)GetSysColor(17));
                    SetBkColor((nint)w, (int)GetSysColor(15)); return GetSysColorBrush(15);
            }
            return null;
        }
        private void CreateControls()
        {
            var common = new CControls { Size = sizeof(CControls), Classes = 0x10 }; // ICC_UPDOWN_CLASS
            if (!InitCommonControlsEx(ref common)) throw new Win32Exception("Could not initialize cache spinners.");
            nint ChildWindow(string cls, int id, uint flags, uint ex = 0)
            {
                nint child = Checked(CreateWindowExW(ex, cls, "", Child | Visible | flags, 0, 0, 1, 1, hwnd, id, instance, 0));
                children.Add(child); return child;
            }
            nint Label(int id) => ChildWindow("STATIC", id, 0x200); // SS_CENTERIMAGE
            presetLabel = Label(80); preset = ChildWindow("COMBOBOX", PresetId, TabStop | VScroll | 3); // CBS_DROPDOWNLIST
            for (int i = 0; i < headers.Length; i++) headers[i] = Label(81 + i);
            for (int i = 0; i <= Idle; i++)
            {
                labels[i] = Label(120 + i); edits[i] = ChildWindow("EDIT", FirstEdit + i, TabStop | 0x2000 | 2, 0x200); // ES_NUMBER | ES_RIGHT
                spins[i] = ChildWindow("msctls_updown32", 110 + i, 0x1a6); // SETBUDDYINT | ALIGNRIGHT | ARROWKEYS | HOTTRACK | NOTHOUSANDS
                SendMessageW(spins[i], SetRange32, i == Idle ? 5 : 0, i == Idle ? 3600 : 4096); SendMessageW(spins[i], SetBuddy, edits[i], 0);
                Pair accel = new() { B = i == Idle ? 5 : 16 }; SendMessageW(spins[i], SetAccel, 1, (nint)(&accel));
                if (i < Idle) { currentBytes[i] = Label(FirstCurrent + i); pinnedBytes[i] = Label(FirstPinned + i); }
            }
            unit = Label(87); never = ChildWindow("BUTTON", NeverId, TabStop | 3); // BS_AUTOCHECKBOX
            note = ChildWindow("STATIC", 88, 0); error = Label(ErrorId);
            restore = ChildWindow("BUTTON", RestoreId, TabStop); ok = ChildWindow("BUTTON", 1, TabStop | 1); cancel = ChildWindow("BUTTON", 2, TabStop);
        }
        private void CommandFor(int id, int notification)
        {
            if (commit is not null) return;
            var model = draft!;
            if (id == PresetId && notification == 1)
            {
                int i = (int)SendMessageW(preset, ComboSelection, 0, 0);
                if ((uint)i < CacheBudgets.Tiers.Length) { model.Select(CacheBudgets.Tiers[i]); Fill(); }
                else SetTier(); // Custom is descriptive, not a second set of values.
            }
            else if (id is >= FirstEdit and <= FirstEdit + Idle && notification == 0x300)
            { model.Values[id - FirstEdit] = Text(edits[id - FirstEdit]); ClearError(); if (id < FirstEdit + Idle) SetTier(); }
            else if (notification == 0) switch (id)
            {
                case NeverId: model.Never = SendMessageW(never, 0xf0, 0, 0) != 0; EnableIdle(); ClearError(); break;
                case RestoreId: model.Restore(); Fill(); break;
                case 1: Apply(); break;
                case 2: Hide(); break;
            }
        }
        private void Apply()
        {
            if (commit is not null || draft is null) return;
            if (!draft.Prepare(out var commands, out errorRow))
            {
                ErrorLabel(); if (activate) SetFocus(edits[errorRow]); SendMessageW(edits[errorRow], EditSel, 0, -1); return;
            }
            if (commands.Length == 0) { Hide(); return; }
            commit = port.CommitCache(commands); EnableWindow(hwnd, false);
        }
        private void Hide()
        {
            if (commit is not null) return;
            KillTimer(hwnd, 1); ShowWindow(hwnd, 0); draft = null; refresh = null; usage = null;
        }
        private void Tick()
        {
            if (draft is null) return;
            if (chinese != Ui.Chinese) { Labels(); Layout(); }
            if (commit is { IsCompleted: true } applied)
            {
                commit = null; EnableWindow(hwnd, true);
                if (applied.IsCompletedSuccessfully && !applied.Result.Success) SetWindowTextW(error, applied.Result.Text);
                else if (applied.Exception is { } ex) SetWindowTextW(error, ex.GetBaseException().Message);
                else { Hide(); return; }
            }
            if (refresh is { IsCompleted: true } reading)
            {
                refresh = null;
                if (reading.IsCompletedSuccessfully) { usage = reading.Result; Usage(); }
                else if (reading.Exception is { } ex) log.Write(LogLevel.Warn, LogSource.Console, ex.GetBaseException().Message);
            }
            long now = Environment.TickCount64;
            if (refresh is null && now >= nextRefresh) { refresh = port.CacheSnapshot(); nextRefresh = now + 1000; }
        }
        private void ClearError() { errorRow = -1; SetWindowTextW(error, ""); }
        private void ErrorLabel() => SetWindowTextW(error, errorRow < 0 ? "" : errorRow == Idle ? Ui[UiText.CacheIdleError] : Ui.Format(UiText.CacheBudgetError, Ui[CacheDialogModel.Names[errorRow]]));
        private void EnableIdle() { EnableWindow(edits[Idle], !draft!.Never); EnableWindow(spins[Idle], !draft.Never); }
        private void SetTier() => SendMessageW(preset, ComboSelect, draft!.Tier is int tier ? CacheBudgets.Tiers.IndexOf(tier) : CacheBudgets.Tiers.Length, 0);
        private void Fill()
        {
            updating = true;
            try
            {
                for (int i = 0; i <= Idle; i++) SetWindowTextW(edits[i], draft!.Values[i]);
                SendMessageW(never, 0xf1, draft!.Never ? 1 : 0, 0); EnableIdle(); SetTier(); ClearError();
            }
            finally { updating = false; }
        }
        private void Labels()
        {
            chinese = Ui.Chinese; SetWindowTextW(hwnd, Ui[UiText.CacheTitle]); SetWindowTextW(presetLabel, Ui[UiText.CachePreset]);
            SendMessageW(preset, 0x14b, 0, 0); // CB_RESETCONTENT
            foreach (int n in CacheBudgets.Tiers) SendText(preset, ComboAdd, 0, CacheBudgets.Label(Ui, n, true));
            SendText(preset, ComboAdd, 0, Ui[UiText.PsCustom]); SetTier();
            UiText[] names = [UiText.CacheImage, UiText.CacheTexture, UiText.CacheAudio, UiText.CacheGlyphs, UiText.CacheEvict];
            for (int i = 0; i <= Idle; i++) SetWindowTextW(labels[i], Ui[names[i]]);
            SetWindowTextW(headers[0], Ui[UiText.CacheBudget]); SetWindowTextW(headers[1], Ui[UiText.PsCurrent]); SetWindowTextW(headers[2], Ui[UiText.PsPinned]);
            SetWindowTextW(unit, Ui[UiText.CacheUnit]); SetWindowTextW(never, Ui[UiText.CacheDisable]); SetWindowTextW(note, Ui[UiText.CacheExplanation]);
            SetWindowTextW(restore, Ui[UiText.CacheRestore]); SetWindowTextW(ok, Ui[UiText.FontOk]); SetWindowTextW(cancel, Ui[UiText.FontCancel]); ErrorLabel();
        }
        private void Usage()
        {
            var rows = usage!.Usage;
            static string Bytes(long bytes) => FormattableString.Invariant($"{(double)bytes / CacheBudgets.MiB:F1} MiB");
            for (int i = 0; i < Idle; i++)
            {
                SetWindowTextW(currentBytes[i], rows.IsDefaultOrEmpty ? "—" : Bytes(rows[i].Bytes));
                SetWindowTextW(pinnedBytes[i], rows.IsDefaultOrEmpty || i == 3 ? "—" : Bytes(rows[i].PinnedBytes));
            }
        }
        private int S(int px) => (int)Math.Round(px * dpi / 96d);
        private Pair OuterSize()
        {
            Rect r = new() { Right = S(Width), Bottom = S(Height) }; AdjustWindowRectExForDpi(ref r, Style, false, ExStyle, dpi);
            return new() { A = r.Right - r.Left, B = r.Bottom - r.Top };
        }
        private void RecreateFont()
        {
            var old = uiFont; uiFont = Checked(CreateFontW(-S(14), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI"));
            foreach (var c in children) SendMessageW(c, SetFont, uiFont, 1);
            if (old != 0) DeleteObject(old);
        }
        private void Layout()
        {
            if (cancel == 0) return;
            const int pad = 10, gap = 6, budgetX = 147, budgetWidth = 105, currentX = 294, pinnedX = 422;
            void Put(nint c, int x, int y, int width, int h = 26) => Move(c, S(x), S(y), S(width), S(h));
            Put(presetLabel, pad, pad, budgetX - pad - gap); Put(preset, budgetX, pad, 208, 200);
            SendMessageW(preset, 0x153, -1, S(26) - S(6)); // CB_SETITEMHEIGHT (selection field + themed borders)
            Put(headers[0], budgetX, 48, budgetWidth); Put(headers[1], currentX, 48, 110); Put(headers[2], pinnedX, 48, 110);
            int spinWidth = GetSystemMetricsForDpi(2, dpi);
            for (int i = 0; i <= Idle; i++)
            {
                int y = i == Idle ? 214 : 80 + i * 32;
                Put(labels[i], pad, y, budgetX - pad - gap);
                Move(edits[i], S(budgetX), S(y), S(budgetWidth) - spinWidth + 1, S(26));
                Move(spins[i], S(budgetX + budgetWidth) - spinWidth, S(y), spinWidth, S(26));
                if (i < Idle) { Put(currentBytes[i], currentX, y, 110); Put(pinnedBytes[i], pinnedX, y, 110); }
            }
            Put(unit, budgetX + budgetWidth + gap, 214, 24); Put(never, currentX, 214, 160);
            Put(note, pad, 252, Width - 2 * pad, 40); Put(error, pad, 298, Width - 2 * pad);
            nint dc = GetDC(hwnd), old = SelectObject(dc, uiFont);
            try
            {
                int ButtonWidth(nint c) { string s = Text(c).Replace("&", "", StringComparison.Ordinal); GetTextExtentPoint32W(dc, s, s.Length, out var size); return Math.Max(S(80), size.A + S(24)); }
                int cw = ButtonWidth(cancel), ow = ButtonWidth(ok), right = S(Width - pad), y = S(330);
                Move(restore, S(pad), y, ButtonWidth(restore), S(26)); Move(ok, right - cw - S(gap) - ow, y, ow, S(26)); Move(cancel, right - cw, y, cw, S(26));
            }
            finally { SelectObject(dc, old); ReleaseDC(hwnd, dc); }
        }

        [StructLayout(LayoutKind.Sequential)] private struct SpinChange { public NotifyHeader Header; public int Position, Delta; }
        [DllImport("user32")] private static extern nint SetThreadDpiAwarenessContext(nint context);
        [DllImport("user32")] private static extern bool AdjustWindowRectExForDpi(ref Rect r, uint style, bool menu, uint ex, uint dpi);
        [DllImport("user32")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    }
}
