using System.Globalization;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    internal sealed class SpeedDialog : ToolDialog
    {
        internal const int InputId = 100, MaxId = 101, HintId = 102, ErrorId = 103;
        private const int Width = 400, Height = 178;
        private SpeedDialogSnapshot? opening;
        private Task<DebugReply>? commit;
        private bool chinese, hasError, updating;
        private nint label, input, unit, maximum, hint, error, ok, cancel;

        internal SpeedDialog(DebugCommandQueue port, PlayerLog log, nint anchor, bool activate)
            : base(port, log, anchor, activate, "Speed", Width, Height) => Start(wait: true);

        internal void Show(SpeedDialogSnapshot snapshot)
        {
            Interlocked.Exchange(ref opening, snapshot); PostMessageW(hwnd, Open, 0, 0);
        }

        protected override bool PreTranslate(ref Message msg)
        {
            if (msg.Id is not (KeyDown or 0x104)) return false;
            if (msg.W is 9 or 13 or 27 or >= 0x25 and <= 0x28 && Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
            if (msg.W == 13) { Apply(); return true; }
            if (msg.W == 27) { Hide(); return true; }
            return false;
        }

        protected override nint? MessageForWindow(uint msg, nuint w, nint l)
        {
            switch (msg)
            {
                case Open:
                    if (Interlocked.Exchange(ref opening, null) is not { } snapshot) return 0;
                    updating = true;
                    try
                    {
                        SetWindowTextW(input, PlaybackSpeedText.Number(snapshot.Speed));
                        SendMessageW(maximum, 0xf1, snapshot.IsMax ? 1 : 0, 0);
                    }
                    finally { updating = false; }
                    EnableInput(); ClearError(); Labels(); Layout(); EnsureOnScreen();
                    ShowWindow(hwnd, activate ? 5 : 4);
                    if (activate) { SetForegroundWindow(hwnd); SetFocus(input); SendMessageW(input, EditSel, 0, -1); }
                    return 0;
                case Close: Hide(); return 0;
                case Timer: Tick(); return 0;
                case Command when !updating: CommandFor((int)(w & 0xffff), (int)(w >> 16)); return 0;
                case 0x138 when l == hint || l == error:
                    SetTextColor((nint)w, l == error ? Rgb(196, 43, 28) : (int)GetSysColor(17));
                    SetBkColor((nint)w, (int)GetSysColor(15)); return GetSysColorBrush(15);
            }
            return null;
        }

        protected override void CreateControls()
        {
            label = ChildWindow("STATIC", 80, 0x200);
            input = ChildWindow("EDIT", InputId, TabStop | 0x80 | 2, 0x200); // ES_AUTOHSCROLL | ES_RIGHT; ES_NUMBER is intentionally absent.
            unit = ChildWindow("STATIC", 81, 0x200);
            maximum = ChildWindow("BUTTON", MaxId, TabStop | 3); // BS_AUTOCHECKBOX
            hint = ChildWindow("STATIC", HintId, 0x2000); // SS_EDITCONTROL permits the two-line hint.
            error = ChildWindow("STATIC", ErrorId, 0x200);
            ok = ChildWindow("BUTTON", 1, TabStop | 1); cancel = ChildWindow("BUTTON", 2, TabStop);
            SetTimer(hwnd, 1, 100, 0);
        }

        private void CommandFor(int id, int notification)
        {
            if (id == MaxId && notification == 0) { EnableInput(); ClearError(); }
            else if (id == 1 && notification == 0) Apply();
            else if (id == 2 && notification == 0) Hide();
        }

        private void Apply()
        {
            if (commit is not null) return;
            bool isMax = SendMessageW(maximum, 0xf0, 0, 0) != 0;
            double speed = 0;
            if (!isMax && (!double.TryParse(Text(input), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out speed) || !PlaybackClock.Supports(speed)))
            { Error(); SetFocus(input); SendMessageW(input, EditSel, 0, -1); return; }
            string command = isMax ? "speed max" : string.Create(CultureInfo.InvariantCulture, $"speed {speed:0.################}");
            commit = port.Submit(command); EnableWindow(hwnd, false);
        }

        private void Tick()
        {
            if (chinese != Ui.Chinese) Labels();
            if (commit is not { IsCompleted: true } result) return;
            commit = null; EnableWindow(hwnd, true);
            if (result.IsCompletedSuccessfully && result.Result.Success) { Hide(); return; }
            if (result.Exception is { } ex) SetWindowTextW(error, ex.GetBaseException().Message);
            else if (result.IsCompletedSuccessfully) SetWindowTextW(error, result.Result.Text);
            hasError = true;
        }

        private void Labels()
        {
            chinese = Ui.Chinese; SetWindowTextW(hwnd, Ui[UiText.SpeedDialogTitle]); SetWindowTextW(label, Ui[UiText.SpeedInputLabel]);
            SetWindowTextW(unit, "×"); SetWindowTextW(maximum, Ui[UiText.SpeedUseMax]); SetWindowTextW(hint, Ui[UiText.SpeedHint]);
            SetWindowTextW(ok, Ui[UiText.FontOk]); SetWindowTextW(cancel, Ui[UiText.FontCancel]); if (hasError) SetWindowTextW(error, Ui[UiText.SpeedRangeError]);
        }

        private void EnableInput() => EnableWindow(input, SendMessageW(maximum, 0xf0, 0, 0) == 0);
        private void ClearError() { hasError = false; SetWindowTextW(error, ""); }
        private void Error() { hasError = true; SetWindowTextW(error, Ui[UiText.SpeedRangeError]); }
        private void Hide()
        {
            if (commit is not null) return;
            ShowWindow(hwnd, 0); ClearError();
        }

        protected override void Layout()
        {
            if (cancel == 0) return;
            void Put(nint c, int x, int y, int w, int h = 26) => Move(c, S(x), S(y), S(w), S(h));
            Put(label, 10, 12, 170); Put(input, 186, 12, 100); Put(unit, 292, 12, 20);
            // Microsoft YaHei UI's Win32 static line metrics need 36 physical logical pixels for
            // two lines at the specified -14px font; the following error row still starts at y=114.
            Put(maximum, 10, 46, 250); Put(hint, 10, 78, 380, 36); Put(error, 10, 114, 380, 20);
            Put(ok, 220, 142, 80); Put(cancel, 310, 142, 80);
        }
    }
}
