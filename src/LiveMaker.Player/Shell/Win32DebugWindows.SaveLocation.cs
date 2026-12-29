using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    internal sealed class SaveLocationDialog : ToolDialog
    {
        internal const int DefaultId = 100, GameId = 101, PathId = 102, BrowseId = 103, ActiveId = 104, CliId = 105,
            WarningId = 106, ErrorId = 107;
        private const int Width = 540, Height = 282;
        private readonly DialogSlot picker = new();
        private SaveLocationUiSnapshot? opening;
        private SaveLocationUiSnapshot? draft;
        private Task<DebugReply>? commit;
        private bool updating, chinese;
        private nint defaultLabel, gameLabel, pathLabel, defaultCombo, gameCombo, pathEdit, browse, active, cli, warning, error, ok, cancel;

        internal SaveLocationDialog(DebugCommandQueue port, PlayerLog log, nint anchor, bool activate)
            : base(port, log, anchor, activate, "SaveLocation", Width, Height) => Start(wait: true);

        internal void Show(SaveLocationUiSnapshot snapshot)
        {
            Interlocked.Exchange(ref opening, snapshot);
            PostMessageW(hwnd, Open, 0, 0);
        }

        protected override void CreateControls()
        {
            defaultLabel = ChildWindow("STATIC", 80, 0x200); gameLabel = ChildWindow("STATIC", 81, 0x200); pathLabel = ChildWindow("STATIC", 82, 0x200);
            defaultCombo = ChildWindow("COMBOBOX", DefaultId, TabStop | VScroll | 3); gameCombo = ChildWindow("COMBOBOX", GameId, TabStop | VScroll | 3);
            pathEdit = ChildWindow("EDIT", PathId, TabStop | 0x80, 0x200); browse = ChildWindow("BUTTON", BrowseId, TabStop);
            active = ChildWindow("STATIC", ActiveId, 0x8280); cli = ChildWindow("STATIC", CliId, 0x4280); warning = ChildWindow("STATIC", WarningId, 0x2000);
            error = ChildWindow("STATIC", ErrorId, 0x2000); ok = ChildWindow("BUTTON", 1, TabStop | 1); cancel = ChildWindow("BUTTON", 2, TabStop);
        }

        protected override bool PreTranslate(ref Message msg)
        {
            if (msg.Id is not (KeyDown or 0x104) || Composing(msg.Window)) return false;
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
                    draft = snapshot; Labels(); Fill(); Layout(); EnsureOnScreen(); ShowWindow(hwnd, activate ? 5 : 4); SetTimer(hwnd, 1, 100, 0);
                    if (activate) SetFocus(defaultCombo); return 0;
                case Close: Hide(); return 0;
                case Timer:
                    if (chinese != Ui.Chinese) { Labels(); Layout(); }
                    CompleteCommit(); return 0;
                case Command when draft is not null && !updating:
                    CommandFor((int)(w & 0xffff), (int)(w >> 16)); return 0;
                case 0x138 when l == warning || l == error || l == cli || l == active:
                    SetTextColor((nint)w, l == error ? Rgb(196, 43, 28) : l == warning && NativeSelected() ? Rgb(202, 80, 16) : (int)GetSysColor(17));
                    SetBkColor((nint)w, (int)GetSysColor(15)); return GetSysColorBrush(15);
            }
            return null;
        }

        private void CommandFor(int id, int notification)
        {
            if (commit is not null) return;
            if (id is DefaultId or GameId && notification == 1) { Refresh(); return; }
            if (id == BrowseId && notification == 0)
            {
                string? selected = Win32PathDialogs.Modal(hwnd, new(PathPurpose.SaveLocation, Ui.Chinese, Text(pathEdit)), picker);
                if (selected is not null) { SetWindowTextW(pathEdit, selected); ClearError(); Refresh(); }
            }
            else if (id == 1 && notification == 0) Apply();
            else if (id == 2 && notification == 0) Hide();
        }

        private void Apply()
        {
            if (commit is not null || draft is null) return;
            if (!TryEdit(out var edit)) { SetWindowTextW(error, Ui[UiText.SaveLocBadPath]); return; }
            commit = port.ApplySaveLocation(edit); EnableWindow(hwnd, false);
        }

        private void CompleteCommit()
        {
            if (commit is not { IsCompleted: true } result) return;
            commit = null; EnableWindow(hwnd, true);
            if (result.IsCompletedSuccessfully && result.Result.Success) Hide();
            else if (result.IsCompletedSuccessfully) SetWindowTextW(error, result.Result.Text);
            else if (result.Exception is { } exception) SetWindowTextW(error, exception.GetBaseException().Message);
        }

        private bool TryEdit(out SaveLocationEdit edit)
        {
            int gameIndex = (int)SendMessageW(gameCombo, ComboSelection, 0, 0);
            SaveLocationMode? gameMode = gameIndex switch { 0 => null, 1 => SaveLocationMode.GameData, 2 => SaveLocationMode.PlayerData,
                3 => SaveLocationMode.GameNative, 4 => SaveLocationMode.Custom, _ => null };
            string? custom = gameMode == SaveLocationMode.Custom ? Text(pathEdit) : null;
            if (gameMode == SaveLocationMode.Custom)
            {
                try { custom = SaveLocationResolver.ValidateCustomPath(custom, draft!.GameDirectory); }
                catch (ArgumentException) { edit = null!; return false; }
            }
            edit = new(DefaultMode(), gameMode, custom); return true;
        }

        private SaveLocationMode DefaultMode() => (int)SendMessageW(defaultCombo, ComboSelection, 0, 0) switch
        {
            0 => SaveLocationMode.GameData, 1 => SaveLocationMode.PlayerData, 2 => SaveLocationMode.GameNative, _ => SaveLocationMode.GameData
        };

        private void Refresh()
        {
            int index = (int)SendMessageW(gameCombo, ComboSelection, 0, 0); bool custom = index == 4;
            EnableWindow(pathEdit, custom); EnableWindow(browse, custom);
            bool native = (int)SendMessageW(defaultCombo, ComboSelection, 0, 0) == 2 || index == 3;
            SetWindowTextW(warning, native ? Ui[UiText.SaveLocNativeWarn] : Ui[UiText.SaveLocNextNote]); InvalidateRect(warning, 0, true); ClearError();
        }

        private void Fill()
        {
            updating = true;
            try
            {
                SendMessageW(defaultCombo, ComboSelect, (nint)(draft!.DefaultMode switch { SaveLocationMode.PlayerData => 1, SaveLocationMode.GameNative => 2, _ => 0 }), 0);
                SendMessageW(gameCombo, ComboSelect, (nint)(draft.GameMode switch { null => 0, SaveLocationMode.GameData => 1, SaveLocationMode.PlayerData => 2,
                    SaveLocationMode.GameNative => 3, SaveLocationMode.Custom => 4, _ => 0 }), 0);
                SetWindowTextW(pathEdit, draft.CustomPath ?? ""); Refresh();
            }
            finally { updating = false; }
        }

        private void Labels()
        {
            chinese = Ui.Chinese; SetWindowTextW(hwnd, Ui[UiText.SaveLocTitle]); SetWindowTextW(defaultLabel, Ui[UiText.SaveLocDefaultLabel]);
            SetWindowTextW(gameLabel, Ui[UiText.SaveLocGameLabel]); SetWindowTextW(pathLabel, Ui[UiText.SaveLocPathLabel]); SetWindowTextW(browse, Ui[UiText.SaveLocBrowse]);
            SetWindowTextW(ok, Ui[UiText.FontOk]); SetWindowTextW(cancel, Ui[UiText.FontCancel]);
            SetWindowTextW(active, Ui.Format(UiText.SaveLocCurrent, draft!.ActiveDirectory)); SetWindowTextW(cli, draft.CommandLineOverride ? Ui[UiText.SaveLocCliOverride] : "");
            updating = true;
            try
            {
                ResetCombo(defaultCombo, [Ui[UiText.SaveLocModeGameData], Ui[UiText.SaveLocModePlayerData], Ui[UiText.SaveLocModeGameNative]]);
                ResetCombo(gameCombo, [Ui[UiText.SaveLocFollowDefault], Ui[UiText.SaveLocModeGameData], Ui[UiText.SaveLocModePlayerData], Ui[UiText.SaveLocModeGameNative], Ui[UiText.SaveLocCustomPath]]);
            }
            finally { updating = false; }
            Refresh();
        }

        private void ResetCombo(nint combo, string[] values)
        {
            int selected = (int)SendMessageW(combo, ComboSelection, 0, 0);
            SendMessageW(combo, 0x14b, 0, 0); foreach (string value in values) SendText(combo, ComboAdd, 0, value);
            if (selected >= 0 && selected < values.Length) SendMessageW(combo, ComboSelect, selected, 0);
        }

        private bool NativeSelected() => (int)SendMessageW(defaultCombo, ComboSelection, 0, 0) == 2 ||
            (int)SendMessageW(gameCombo, ComboSelection, 0, 0) == 3;

        private void ClearError() => SetWindowTextW(error, "");
        private void Hide() { KillTimer(hwnd, 1); ShowWindow(hwnd, 0); draft = null; commit = null; }
        protected override void Closed() => picker.RaiseIfBusy();

        protected override void Layout()
        {
            if (cancel == 0 || !GetClientRect(hwnd, out var client)) return;
            int pad = S(10), gap = S(6), labelWidth = S(145), width = client.Right;
            void Put(nint control, int x, int y, int controlWidth, int controlHeight) => Move(control, x, y, controlWidth, controlHeight);
            int browseWidth = ButtonWidth(Text(browse)), okWidth = ButtonWidth(Text(ok)), cancelWidth = ButtonWidth(Text(cancel));
            Put(defaultLabel, pad, S(10), labelWidth, S(26)); Put(defaultCombo, pad + labelWidth + gap, S(10), width - 2 * pad - labelWidth - gap, S(180));
            Put(gameLabel, pad, S(46), labelWidth, S(26)); Put(gameCombo, pad + labelWidth + gap, S(46), width - 2 * pad - labelWidth - gap, S(180));
            SendMessageW(defaultCombo, 0x153, -1, S(24)); SendMessageW(gameCombo, 0x153, -1, S(24));
            Put(pathLabel, pad, S(82), labelWidth, S(26)); Put(pathEdit, pad + labelWidth + gap, S(82), width - 2 * pad - labelWidth - gap - browseWidth - gap, S(26)); Put(browse, width - pad - browseWidth, S(82), browseWidth, S(26));
            Put(active, pad, S(118), width - 2 * pad, S(22));
            bool showCli = draft?.CommandLineOverride == true; ShowWindow(cli, showCli ? 4 : 0);
            Put(cli, pad, S(144), width - 2 * pad, S(20));
            Put(warning, pad, S(168), width - 2 * pad, S(44)); Put(error, pad, S(214), width - 2 * pad, S(22));
            Put(cancel, width - pad - cancelWidth, S(244), cancelWidth, S(26)); Put(ok, width - pad - cancelWidth - gap - okWidth, S(244), okWidth, S(26));
        }

        private int ButtonWidth(string text) => Math.Max(S(80), MeasureText(text) + S(24));
        private int MeasureText(string text)
        {
            string plain = text.Replace("&", "", StringComparison.Ordinal); nint dc = GetDC(hwnd); if (dc == 0) return 0; nint old = SelectObject(dc, uiFont);
            try { return GetTextExtentPoint32W(dc, plain, plain.Length, out var size) ? size.A : 0; }
            finally { SelectObject(dc, old); ReleaseDC(hwnd, dc); }
        }

    }
}
