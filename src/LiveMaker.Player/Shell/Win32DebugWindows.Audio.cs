using System.ComponentModel;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    internal sealed class AudioDialog : ToolDialog
    {
        internal const int SliderId = 100, MuteId = 101, ResetId = 102, ValueId = 103, CloseId = 1;
        private const int ThumbPosition = 4, ThumbTrack = 5, EndTrack = 8;
        private nint label, value, minimum, slider, maximum, mute, shortcut, reset, close;
        private AudioDialogSnapshot? opening;
        private Action<int, bool>? submit;
        private Task<DebugStatus>? status;
        private long version;
        private bool chinese, muted, dragging, pending, stale;
        private int Position => (int)SendMessageW(slider, 0x400, 0, 0); // TBM_GETPOS

        internal AudioDialog(DebugCommandQueue port, PlayerLog log, nint anchor, bool activate)
            : base(port, log, anchor, activate, "Audio", 380, 154) => Start(wait: true);

        internal void Show(AudioDialogSnapshot snapshot)
        {
            Interlocked.Exchange(ref opening, snapshot);
            PostMessageW(hwnd, Open, 0, 0);
        }

        protected override void CreateControls()
        {
            var common = new CControls { Size = sizeof(CControls), Classes = 4 }; // ICC_BAR_CLASSES
            if (!InitCommonControlsEx(ref common)) throw new Win32Exception();
            const uint centered = 0x200, number = centered | 0x80, right = number | 2;
            label = ChildWindow("STATIC", 80, centered);
            value = ChildWindow("STATIC", ValueId, right);
            minimum = ChildWindow("STATIC", 81, number);
            slider = ChildWindow("msctls_trackbar32", SliderId, TabStop | 0x10); // TBS_HORZ | TBS_NOTICKS
            SendMessageW(slider, 0x406, 0, 100 << 16); // TBM_SETRANGE
            SendMessageW(slider, 0x417, 0, 1); // TBM_SETLINESIZE
            SendMessageW(slider, 0x415, 0, 10); // TBM_SETPAGESIZE
            maximum = ChildWindow("STATIC", 82, right);
            mute = ChildWindow("BUTTON", MuteId, TabStop | 3);
            shortcut = ChildWindow("STATIC", 83, right);
            reset = ChildWindow("BUTTON", ResetId, TabStop);
            close = ChildWindow("BUTTON", CloseId, TabStop | 1);
            SetWindowTextW(minimum, "0"); SetWindowTextW(maximum, "100");
            SetWindowTextW(shortcut, ConsoleMenu.Keys.Single(k => k.Id == "mute").Caption);
        }

        protected override void Layout()
        {
            if (close == 0) return;
            void Put(nint c, int x, int y, int w, int h = 26) => Move(c, S(x), S(y), S(w), S(h));
            Put(label, 10, 12, 180, 24); Put(value, 196, 12, 174, 24);
            Put(minimum, 10, 43, 16, 24); Put(slider, 30, 40, 304, 30); Put(maximum, 338, 43, 32, 24);
            Put(mute, 10, 78, 180); Put(shortcut, 196, 78, 174);
            Put(reset, 10, 116, 96); Put(close, 290, 116, 80);
        }

        protected override bool PreTranslate(ref Message msg)
        {
            if (msg.Id is not (KeyDown or 0x104)) return false;
            if (msg.W is 9 or 13 or 27 or >= 0x25 and <= 0x28 && Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
            if (msg.W == 27) { Hide(); return true; }
            if (msg.W == 'M' && GetKeyState(17) < 0 && GetKeyState(18) >= 0 && GetKeyState(16) >= 0)
            {
                if ((msg.L & (1 << 30)) == 0) SendMessageW(mute, 0xf5, 0, 0); // BM_CLICK, ignore autorepeat
                return true;
            }
            return false;
        }

        protected override nint? MessageForWindow(uint msg, nuint w, nint l)
        {
            switch (msg)
            {
                case Open:
                    if (Interlocked.Exchange(ref opening, null) is not { } snapshot) return 0;
                    submit = snapshot.SubmitLiveVolume;
                    if (!dragging && !pending) Sync(snapshot.Volume, snapshot.Muted, snapshot.Version);
                    Labels(); Layout(); EnsureOnScreen();
                    ShowWindow(hwnd, activate ? 5 : 4);
                    if (activate) { SetForegroundWindow(hwnd); SetFocus(slider); }
                    SetTimer(hwnd, 1, 100, 0); return 0;
                case Close: Hide(); return 0;
                case Timer: Tick(); return 0;
                case 0x114 when l == slider && IsWindowVisible(hwnd): // WM_HSCROLL
                    Scroll((int)(w & 0xffff)); return 0;
                case Command when (w >> 16) == 0:
                    switch ((int)(w & 0xffff))
                    {
                        case MuteId: CommandAudio(SendMessageW(mute, 0xf0, 0, 0) != 0 ? "mute on" : "mute off"); break;
                        case ResetId: CommandAudio("volume reset"); break;
                        case CloseId: Hide(); break;
                    }
                    return 0;
                case 0x138 when l == minimum || l == maximum || l == shortcut || l == value:
                    return Win32Theme.StaticColor((nint)w, l == value && !muted ? Win32Theme.Text : Win32Theme.MutedText);
            }
            return null;
        }

        private void Labels()
        {
            chinese = Ui.Chinese;
            SetWindowTextW(hwnd, Ui[UiText.AudioDialogTitle]); SetWindowTextW(label, Ui[UiText.AudioDialogVolumeLabel]);
            SetWindowTextW(mute, Ui[UiText.AudioMute]); SetWindowTextW(reset, Ui[UiText.AudioDialogReset]);
            SetWindowTextW(close, Ui[UiText.AudioDialogClose]); Display(Position);
        }

        private void Display(int volume)
        {
            SetWindowTextW(value, muted ? Ui.Format(UiText.AudioDialogValueMuted, volume) : $"{volume}%");
            SendMessageW(mute, 0xf1, muted ? 1 : 0, 0);
            EnableWindow(reset, muted || volume != 100);
            Win32Theme.SetTrackbarMuted(slider, muted);
        }

        private void Scroll(int code)
        {
            if (code > EndTrack) return;
            bool commitNow = code is ThumbPosition or EndTrack;
            if (code == ThumbTrack) dragging = true;
            if (commitNow) dragging = false;
            stale = true; pending = !commitNow;
            int pos = Position;
            submit?.Invoke(pos, commitNow);
            if (pos > 0) muted = false;
            Display(pos);
        }

        private void CommandAudio(string command)
        {
            pending = false; stale = true; version = -1;
            _ = port.Submit(command);
        }

        private void Sync(int volume, bool isMuted, long audioVersion)
        {
            version = audioVersion;
            if (volume != Position || isMuted != muted) pending = false;
            muted = isMuted;
            SendMessageW(slider, 0x405, 1, volume); // TBM_SETPOS never sends WM_HSCROLL.
            Display(volume);
        }

        private void Tick()
        {
            if (!IsWindowVisible(hwnd)) return;
            if (chinese != Ui.Chinese) Labels();
            // Only one asynchronous status request at a time. Never replay a pre-drag reply on release.
            if (status is { IsCompleted: false }) return;
            if (!dragging && !stale && status is { IsCompletedSuccessfully: true } && status.Result.Player is { } p && p.AudioVersion != version)
                Sync(p.MasterVolume, p.Muted, p.AudioVersion);
            stale = false;
            status = dragging ? null : port.Status();
        }

        private void Hide()
        {
            Closed(); KillTimer(hwnd, 1); ShowWindow(hwnd, 0);
        }

        protected override void Closed()
        {
            if (dragging || pending) Scroll(EndTrack);
            status = null;
        }
    }
}
