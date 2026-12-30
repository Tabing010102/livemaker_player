using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Input;

namespace LiveMaker.Player.Shell;

internal sealed partial class Win32DebugWindows
{
    /// <summary>A modeless F3 tool owns its HWNDs, font and message pump on a separate STA.</summary>
    internal abstract class ToolDialog(DebugCommandQueue commands, PlayerLog logger, nint anchor, bool activateWindow,
        string name, int width, int height, bool resizable = false, int minimumWidth = 580, int minimumHeight = 240) : IDisposable
    {
        protected const uint Open = 0x8058;
        private const uint Stop = 0x8059, ExStyle = 0x80; // WS_EX_TOOLWINDOW; no cross-thread owner.
        private uint Style => resizable ? 0xcc0000u : 0xc80000u; // WS_CAPTION | SYSMENU [| THICKFRAME]
        protected readonly DebugCommandQueue port = commands;
        protected readonly PlayerLog log = logger;
        protected readonly bool activate = activateWindow;
        protected ConsoleLocale Ui => port.Locale;
        protected uint dpi = 96;
        protected nint hwnd, uiFont;
        internal nint Handle => hwnd;
        private nint instance;
        private long themeVersion;
        private readonly List<nint> children = [];
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string className = "LiveMaker." + name + "." + Guid.NewGuid().ToString("N");
        private readonly int minimumWidth = minimumWidth, minimumHeight = minimumHeight;
        private Thread thread = null!;
        [ThreadStatic] private static ToolDialog? currentTool;

        protected void Start(bool wait)
        {
            thread = new(Run) { Name = "LiveMaker " + name, IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            if (wait) ready.Task.GetAwaiter().GetResult();
        }

        protected async Task PostOpenWhenReady()
        {
            await ready.Task.ConfigureAwait(false);
            if (!PostMessageW(hwnd, Open, 0, 0)) throw new Win32Exception();
        }

        public void Dispose()
        {
            ready.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            if (ready.Task.IsCompletedSuccessfully) PostMessageW(hwnd, Stop, 0, 0);
            thread.Join();
        }

        private unsafe void Run()
        {
            bool registered = false;
            try
            {
                currentTool = this; PathNative.SetThreadDpiAwarenessContext(-4); instance = GetModuleHandleW(null);
                fixed (char* n = className)
                {
                    var cls = new WindowClass { Name = n, Procedure = &Proc, Instance = instance, Background = 16, Cursor = LoadCursorW(0, 32512) };
                    if (RegisterClassW(ref cls) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                registered = true;
                Win32Theme.Prepare();
                hwnd = Checked(CreateWindowExW(ExStyle, className, "", Style, activate ? 0 : -20000, 0, 1, 1, 0, 0, instance, 0));
                dpi = GetDpiForWindow(hwnd); var outer = OuterSize(width, height);
                var position = PositionOnScreen(anchor, outer.A, outer.B);
                SetWindowPos(hwnd, 0, position.A, position.B, outer.A, outer.B, CNoZOrder | CNoActivate);
                using var watch = new Win32Theme.Watch(hwnd);
                CreateControls(); RecreateFont();
                themeVersion = UiTheme.Version; Win32Theme.ApplyWindow(hwnd);
                ready.SetResult();
                var shortcut = new Win32ConsoleShortcut();
                while (GetMessageW(out var msg, 0, 0, 0) > 0)
                {
                    // Each visible tool already has its own periodic refresh timer.
                    if (msg.Id is Timer or Open) Win32Theme.RefreshIfChanged(hwnd, ref themeVersion);
                    if (shortcut.Consume(msg.Id, msg.W, msg.L))
                    {
                        if (shortcut.TakePress() && anchor != 0) PostMessageW(anchor, Toggle, 0, 0);
                        continue;
                    }
                    if (msg.Id is >= 0x100 and <= 0x109 && IsWindowVisible(hwnd) && (PreTranslate(ref msg) || IsDialogMessageW(hwnd, ref msg))) continue;
                    DispatchNormally(ref msg);
                }
            }
            catch (Exception e) { ready.TrySetException(new InvalidOperationException(e.Message, e)); log.Write(LogLevel.Error, LogSource.Console, Ui.Format(UiText.Failure, e.Message)); }
            finally
            {
                Closed();
                if (hwnd != 0) { Win32Theme.ReleaseClassBrush(hwnd); DestroyWindow(hwnd); }
                if (uiFont != 0) DeleteObject(uiFont);
                if (registered) UnregisterClassW(className, instance); currentTool = null;
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static unsafe nint Proc(nint h, uint msg, nuint w, nint l)
        {
            if (currentTool is { } d && h == d.hwnd)
            {
                try
                {
                    switch (msg)
                    {
                        case Win32Theme.RefreshMessage:
                            Win32Theme.RefreshIfChanged(h, ref d.themeVersion); return 0;
                        case Stop:
                            // Also leave a delete confirmation's nested message loop on game shutdown.
                            nint popup = GetLastActivePopup(h);
                            if (popup != 0 && popup != h) EndDialog(popup, 7); // IDNO
                            PostQuitMessage(0); return 0;
                        case 0x24: d.TrackSize((CMinMax*)l); return 0;
                        case 0x2e0:
                            d.dpi = (uint)w & 0xffff; var r = *(Rect*)l; d.RecreateFont();
                            SetWindowPos(h, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, CNoZOrder | CNoActivate); d.Layout(); return 0;
                    }
                    if (d.MessageForWindow(msg, w, l) is { } result) return result;
                    if (Win32Theme.HandleWindowMessage(h, msg, w, l) is { } themed) return themed;
                }
                catch (Exception e) { d.log.Write(LogLevel.Error, LogSource.Console, d.Ui.Format(UiText.Failure, e.Message)); }
            }
            return DefWindowProcW(h, msg, w, l);
        }

        protected nint ChildWindow(string cls, int id, uint flags, uint ex = 0)
        {
            nint child = Checked(CreateWindowExW(ex, cls, "", Child | Visible | flags, 0, 0, 1, 1, hwnd, id, instance, 0));
            children.Add(child); return child;
        }
        protected int S(int px) => (int)Math.Round(px * dpi / 96d);
        protected void EnsureOnScreen()
        {
            if (!activate || hwnd == 0 || IsWindowVisible(hwnd) || !GetWindowRect(hwnd, out var current)) return;
            int width = current.Right - current.Left, height = current.Bottom - current.Top;
            var position = PositionOnScreen(anchor, width, height);
            SetWindowPos(hwnd, 0, position.A, position.B, width, height, CNoZOrder | CNoActivate);
        }
        private Pair OuterSize(int w, int h)
        {
            Rect r = new() { Right = S(w), Bottom = S(h) }; AdjustWindowRectExForDpi(ref r, Style, false, ExStyle, dpi);
            return new() { A = r.Right - r.Left, B = r.Bottom - r.Top };
        }
        private Pair PositionOnScreen(nint targetWindow, int outerW, int outerH)
        {
            if (!activate) return new() { A = -20000, B = 0 };

            Rect anchorRect = default; Pair cursor = default; nint monitor;
            if (targetWindow != 0 && IsWindowVisible(targetWindow) && GetWindowRect(targetWindow, out anchorRect))
            {
                monitor = MonitorFromRect(ref anchorRect, 2); // MONITOR_DEFAULTTONEAREST
                cursor = new() { A = anchorRect.Left + (anchorRect.Right - anchorRect.Left) / 2, B = anchorRect.Top + (anchorRect.Bottom - anchorRect.Top) / 2 };
            }
            else if (GetCursorPos(out cursor))
            {
                monitor = MonitorFromPoint(ref cursor, 2); // MONITOR_DEFAULTTONEAREST
            }
            else
            {
                SystemParametersInfoW(0x30, 0, out var primary, 0); // SPI_GETWORKAREA
                return ClampPosition(primary, primary.Left + (primary.Right - primary.Left) / 2, primary.Top + (primary.Bottom - primary.Top) / 2, outerW, outerH);
            }
            if (monitor == 0)
            {
                SystemParametersInfoW(0x30, 0, out var primary, 0);
                return ClampPosition(primary, cursor.A, cursor.B, outerW, outerH);
            }
            var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(monitor, ref info))
            {
                SystemParametersInfoW(0x30, 0, out var primary, 0);
                return ClampPosition(primary, cursor.A, cursor.B, outerW, outerH);
            }
            return ClampPosition(info.Work, cursor.A, cursor.B, outerW, outerH);
        }
        private static Pair ClampPosition(Rect work, int centerX, int centerY, int outerW, int outerH)
        {
            var position = ClampToWorkArea(work.Left, work.Top, work.Right, work.Bottom, centerX, centerY, outerW, outerH);
            return new() { A = position.X, B = position.Y };
        }
        internal static (int X, int Y) ClampToWorkArea(int workLeft, int workTop, int workRight, int workBottom,
            int centerX, int centerY, int outerW, int outerH) =>
            (Math.Clamp(centerX - outerW / 2, workLeft, Math.Max(workLeft, workRight - outerW)),
             Math.Clamp(centerY - outerH / 2, workTop, Math.Max(workTop, workBottom - outerH)));
        private unsafe void TrackSize(CMinMax* sizes)
        {
            if (resizable) sizes->MinTrack = OuterSize(minimumWidth, minimumHeight);
            else sizes->MinTrack = sizes->MaxTrack = OuterSize(width, height);
        }
        private void RecreateFont()
        {
            var old = uiFont; uiFont = Checked(CreateFontW(-S(14), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI"));
            foreach (var c in children) SendMessageW(c, SetFont, uiFont, 1);
            if (old != 0) DeleteObject(old);
        }
        protected abstract void CreateControls();
        protected abstract void Layout();
        protected abstract nint? MessageForWindow(uint msg, nuint w, nint l);
        protected abstract bool PreTranslate(ref Message msg);
        protected virtual void Closed() { }
    }

    [DllImport("user32")] private static extern nint GetLastActivePopup(nint hwnd);
    [DllImport("user32")] private static extern bool EndDialog(nint dialog, nint result);
    [DllImport("user32")] private static extern bool AdjustWindowRectExForDpi(ref Rect r, uint style, bool menu, uint ex, uint dpi);
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public uint Size; public Rect Monitor, Work; public uint Flags; }
    [DllImport("user32")] private static extern nint MonitorFromRect(ref Rect rect, uint flags);
    [DllImport("user32")] private static extern nint MonitorFromPoint(ref Pair point, uint flags);
    [DllImport("user32")] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32")] private static extern bool GetCursorPos(out Pair point);
    [DllImport("user32")] private static extern bool SystemParametersInfoW(uint action, uint parameter, out Rect rect, uint flags);
}
