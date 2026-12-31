using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

/// <summary>Win32 application policy, frames and native control themes. Only the owning STA
/// applies a change. The game window uses the frame path alone, leaving its client to raylib.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class Win32Theme
{
    private static bool IsDark => UiTheme.IsDark;
    private static uint Rgb(int r, int g, int b) => (uint)(r | g << 8 | b << 16);
    internal static uint WindowBg => IsDark ? 0x202020 : GetSysColor(15);
    internal static uint SurfaceBg => IsDark ? 0x191919 : GetSysColor(5);
    internal static uint ControlBg => IsDark ? 0x2d2d2d : GetSysColor(15);
    internal static uint HeaderBg => IsDark ? 0x262626 : GetSysColor(15);
    internal static uint MenuHotBg => IsDark ? 0x383838 : GetSysColor(29);
    internal static uint Border => IsDark ? 0x444444 : GetSysColor(16);
    internal static uint Text => IsDark ? 0xf0f0f0 : GetSysColor(8);
    internal static uint MutedText => IsDark ? 0xa0a0a0 : GetSysColor(17);
    internal static uint SelectionBg => IsDark ? Rgb(38, 79, 120) : GetSysColor(13);
    internal static uint SelectionText => IsDark ? 0xffffff : GetSysColor(14);
    internal static uint Success => IsDark ? Rgb(108, 203, 95) : Rgb(16, 124, 16);
    internal static uint Error => IsDark ? Rgb(255, 130, 120) : Rgb(196, 43, 28);
    internal static uint Warning => IsDark ? Rgb(252, 185, 75) : Rgb(202, 80, 16);
    internal static uint Locked => IsDark ? Rgb(100, 181, 246) : Rgb(0, 90, 180);

    // These immutable brushes live for the process, independent of which STA first uses them.
    private static readonly nint WindowBgBrush = CreateSolidBrush(0x202020), SurfaceBgBrush = CreateSolidBrush(0x191919),
        ControlBgBrush = CreateSolidBrush(0x2d2d2d), HeaderBgBrush = CreateSolidBrush(0x262626),
        MenuHotBgBrush = CreateSolidBrush(0x383838), BorderBrush = CreateSolidBrush(0x444444),
        SelectionBgBrush = CreateSolidBrush(Rgb(38, 79, 120)), TextBrush = CreateSolidBrush(0xf0f0f0),
        MutedTextBrush = CreateSolidBrush(0xa0a0a0), ThumbBrush = CreateSolidBrush(0xcdcdcd),
        HotThumbBrush = CreateSolidBrush(Rgb(96, 165, 250));
    internal static nint BrushWindow => IsDark ? WindowBgBrush : GetSysColorBrush(15);
    internal static nint BrushSurface => IsDark ? SurfaceBgBrush : GetSysColorBrush(5);
    internal static nint BrushSelection => IsDark ? SelectionBgBrush : GetSysColorBrush(13);
    internal static nint BrushBorder => IsDark ? BorderBrush : GetSysColorBrush(16);

    private static readonly Lock PolicyGate = new();
    private static long policyVersion;
    private static readonly int Build = Environment.OSVersion.Version.Build;
    // Undocumented UxTheme exports are optional. Ordinal 135 changed signature in 1903.
    private static readonly nint Ux = Build >= 17763 ? LoadLibraryW("uxtheme.dll") : 0;
    private static nint Ordinal(int number) => Ux == 0 ? 0 : GetProcAddress(Ux, number);
    private static readonly delegate* unmanaged[Stdcall]<nint, byte, byte> AllowWindow = (delegate* unmanaged[Stdcall]<nint, byte, byte>)Ordinal(133);
    private static readonly nint AppPolicy = Ordinal(135);
    private static readonly delegate* unmanaged[Stdcall]<void> FlushMenuThemes = (delegate* unmanaged[Stdcall]<void>)Ordinal(136);

    internal static void Prepare()
    {
        lock (PolicyGate)
        {
            long version = UiTheme.Version;
            if (policyVersion == version) return;
            var mode = UiTheme.IsHighContrast ? UiThemeMode.Light : UiTheme.Mode;
            if (AppPolicy != 0)
            {
                if (Build >= 18362)
                    ((delegate* unmanaged[Stdcall]<int, int>)AppPolicy)(mode switch { UiThemeMode.Auto => 1, UiThemeMode.Dark => 2, _ => 3 });
                else ((delegate* unmanaged[Stdcall]<byte, byte>)AppPolicy)((byte)(IsDark ? 1 : 0));
            }
            if (FlushMenuThemes != null) FlushMenuThemes();
            policyVersion = version;
        }
    }

    private static void AllowDarkWindow(nint hwnd)
    {
        if (AllowWindow != null) AllowWindow(hwnd, (byte)(IsDark ? 1 : 0));
    }

    internal static void ApplyFrame(nint hwnd)
    {
        Prepare(); AllowDarkWindow(hwnd);
        int dark = IsDark ? 1 : 0;
        if (DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) < 0)
            DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
        PathNative.SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x37); // FRAMECHANGED, no move/size/z-order/activation
        if (Build < 22000 && IsWindowVisible(hwnd))
        {
            // Windows 10 caches an already visible caption until its nonclient state changes.
            // Ask USER to refresh the frame only; this never activates the window or moves focus.
            bool active = GetActiveWindow() == hwnd;
            DefWindowProcW(hwnd, 0x86, active ? 0u : 1u, 0);
            DefWindowProcW(hwnd, 0x86, active ? 1u : 0u, 0);
        }
    }

    internal const uint RefreshMessage = 0x82d1;
    internal sealed class Watch : IDisposable
    {
        private readonly nint window;
        internal Watch(nint hwnd) { window = hwnd; UiTheme.Changed += Wake; }
        private void Wake() => PathNative.PostMessageW(window, RefreshMessage, 0, 0);
        public void Dispose() => UiTheme.Changed -= Wake;
    }

    internal static void SystemMessage(uint msg, nuint w, nint l)
    {
        if (msg == 0x31a || msg == 0x1a && (w == 0x43 || l != 0 &&
            string.Equals(Marshal.PtrToStringUni(l), "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase)))
            UiTheme.Refresh();
    }

    internal static bool RefreshIfChanged(nint hwnd, ref long version)
    {
        long next = UiTheme.Version;
        if (hwnd == 0 || next == version) return false;
        version = next;
        ApplyWindow(hwnd);
        return true;
    }

    internal static void ApplyWindow(nint hwnd)
    {
        ClassBrush(hwnd, BrushWindow);
        ApplyFrame(hwnd);
        EnumChildWindows(hwnd, &ApplyControl, hwnd);
        RedrawWindow(hwnd, 0, 0, 0x585); // INVALIDATE | ERASE | ALLCHILDREN | UPDATENOW | FRAME
    }

    // Detach the shared brush before unregistering a window class (Windows owns class brushes).
    internal static void ReleaseClassBrush(nint hwnd) => ClassBrush(hwnd, GetSysColorBrush(15));
    private static void ClassBrush(nint hwnd, nint brush)
    {
        if (IntPtr.Size == 8) SetClassLongPtrW(hwnd, -10, brush);
        else SetClassLongW(hwnd, -10, (uint)brush);
    }

    private static string ClassName(nint hwnd)
    {
        char* buffer = stackalloc char[64];
        return new string(buffer, 0, GetClassNameW(hwnd, buffer, 64)).ToUpperInvariant();
    }

    private static void NativeTheme(nint control, string? dark, string? light = null)
    {
        if (control == 0) return;
        AllowDarkWindow(control);
        SetWindowTheme(control, IsDark ? dark : light, null);
    }

    // All framed tool controls are created with WS_EX_CLIENTEDGE. Its classic raised white
    // bottom/right edges ignore UxTheme. Use the native flat border while dark and restore
    // the original extended style when light, without replacing any client painting.
    private static void FlatBorder(nint h)
    {
        const int edge = 0x200, border = 0x800000;
        int ex = GetWindowLongW(h, -20), style = GetWindowLongW(h, -16);
        bool dark = IsDark;
        if (dark ? (ex & edge) == 0 : (style & border) == 0) return;
        SetWindowLongW(h, -20, dark ? ex & ~edge : ex | edge);
        SetWindowLongW(h, -16, dark ? style | border : style & ~border);
        PathNative.SetWindowPos(h, 0, 0, 0, 0, 0, 0x37);
    }

    internal static void SetDividerStyle(nint h)
    {
        // SS_ETCHEDHORZ creates a WS_EX_STATICEDGE on construction. The plain dark
        // separator uses the same native static and its parent's border brush.
        const int etched = 0x10, staticEdge = 0x20000;
        int style = GetWindowLongW(h, -16), ex = GetWindowLongW(h, -20);
        if (((style & etched) == 0) == IsDark) return;
        SetWindowLongW(h, -16, IsDark ? style & ~etched : style | etched);
        SetWindowLongW(h, -20, IsDark ? ex & ~staticEdge : ex | staticEdge);
        PathNative.SetWindowPos(h, 0, 0, 0, 0, 0, 0x37);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ApplyControl(nint h, nint parent)
    {
        // The combo and report view own the themes of their internal children.
        if (GetParent(h) != parent) return 1;
        string name = ClassName(h);
        if (name is "EDIT" or "LISTBOX" or "SYSLISTVIEW32" or "RICHEDIT50W" || name == "STATIC" && (GetWindowLongW(h, -16) & 31) == 0xd)
            FlatBorder(h);
        const string explorer = "DarkMode_Explorer";
        switch (name)
        {
            case "BUTTON":
                int style = GetWindowLongW(h, -16);
                NativeTheme(h, explorer);
                if ((style & 0x1000) != 0) break; // BS_PUSHLIKE keeps its native toggle face.
                if ((style & 15) is 2 or 3 or 4 or 9) Hook(h, Part.Check);
                else if ((style & 15) == 7) Hook(h, Part.Group);
                break;
            case "EDIT":
                NativeTheme(h, explorer);
                if (IsDark) SetWindowSubclass(h, &EditFrame, 1, 0);
                break;
            case "COMBOBOX":
                NativeTheme(h, "DarkMode_CFD");
                var combo = new ComboInfo { Size = sizeof(ComboInfo) };
                if (GetComboBoxInfo(h, ref combo))
                {
                    NativeTheme(combo.List, explorer, "Explorer");
                    if (combo.Item != h) NativeTheme(combo.Item, explorer);
                }
                break;
            case "LISTBOX": NativeTheme(h, explorer, "Explorer"); break;
            case "RICHEDIT50W": NativeTheme(h, explorer); break;
            case "SYSLISTVIEW32":
                NativeTheme(h, explorer, "Explorer");
                SendMessageW(h, 0x1001, 0, (nint)SurfaceBg); // LVM_SETBKCOLOR
                SendMessageW(h, 0x1026, 0, (nint)SurfaceBg); // LVM_SETTEXTBKCOLOR
                SendMessageW(h, 0x1024, 0, (nint)Text);      // LVM_SETTEXTCOLOR
                nint header = SendMessageW(h, 0x101f, 0, 0);
                NativeTheme(header, "DarkMode_ItemsView", "Explorer");
                if (header != 0) Hook(header, Part.Header);
                break;
            case "MSCTLS_STATUSBAR32": Hook(h, Part.Status); break;
            case "MSCTLS_TRACKBAR32":
                NativeTheme(h, null, null);
                if (IsDark)
                    SetTrackbarMuted(h, GetWindowSubclass(h, &PaintPart, 1, out var data) && (Part)data == Part.TrackbarMuted);
                else
                {
                    // Discard comctl32's cached bitmap before the first native light/contrast paint.
                    SendMessageW(h, 0x31a, 0, 0); // WM_THEMECHANGED
                    RedrawWindow(h, 0, 0, 0x105);
                }
                break;
            case "MSCTLS_UPDOWN32": Hook(h, Part.Spin); break;
        }
        return 1;
    }

    internal static nint StaticColor(nint dc, uint color) => Color(dc, color, WindowBg, BrushWindow);

    // Win10's inactive LVS_SHOWSELALWAYS highlight can use COLOR_BTNFACE, even with
    // DarkMode_Explorer. Override the draw notification only; retain native selection state.
    internal static bool ListSelection(nint list, nuint index, ref uint state, ref uint ink, ref uint background)
    {
        if (!IsDark || (SendMessageW(list, 0x102c, (nint)index, 2) & 2) == 0) return false;
        state &= ~1u; // CDIS_SELECTED
        ink = SelectionText; background = SelectionBg;
        return true;
    }
    private static nint Color(nint dc, uint ink, uint background, nint brush)
    {
        SetBkMode(dc, 2); SetTextColor(dc, ink); SetBkColor(dc, background);
        return brush;
    }

    internal static nint? HandleWindowMessage(nint hwnd, uint msg, nuint w, nint l, nint menuFont = 0)
    {
        SystemMessage(msg, w, l);
        if (!IsDark) return null;
        nint dc = (nint)w;
        switch (msg)
        {
            case 0x14: // WM_ERASEBKGND
                GetClientRect(hwnd, out var client); FillRect(dc, ref client, WindowBgBrush); return 1;
            case 0x133: case 0x134: // WM_CTLCOLOREDIT / LISTBOX
                return Color(dc, Text, SurfaceBg, SurfaceBgBrush);
            case 0x138: // Read-only/disabled edits also send WM_CTLCOLORSTATIC.
                uint ink = IsWindowEnabled(l) ? Text : MutedText;
                return ClassName(l) switch
                {
                    "EDIT" => Color(dc, ink, ControlBg, ControlBgBrush),
                    "RICHEDIT50W" => null, // the log owns its own background and per-run colours
                    _ => StaticColor(dc, ink)
                };
            case 0x135: return StaticColor(dc, Text); // WM_CTLCOLORBTN
            case 0x85 or 0x86 or 0x91 or 0x92 when menuFont != 0 && GetMenu(hwnd) != 0:
                return MenuMessage(hwnd, msg, w, l, menuFont);
        }
        return null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint EditFrame(nint h, uint msg, nuint w, nint l, nuint id, nuint data)
    {
        nint result = DefSubclassProc(h, msg, w, l);
        if (msg == 0x85 && IsDark && GetWindowRect(h, out var bounds))
        {
            var r = new Rect(0, 0, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            nint dc = GetWindowDC(h); FrameRect(dc, ref r, BorderBrush); ReleaseDC(h, dc);
        }
        return result;
    }
}
