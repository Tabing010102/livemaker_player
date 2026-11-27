using System.Runtime.InteropServices;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private const uint Close = 0x10, Size = 5, Command = 0x111, Timer = 0x113, KeyDown = 0x100;
    private const uint Toggle = 0x8001, Inspect = 0x8002, Shutdown = 0x8003;
    private const uint SetFont = 0x30, SetRedraw = 0xb, EditSel = 0xb1, ReplaceSel = 0xc2;
    private const uint ComboAdd = 0x143, ComboSelect = 0x14e, ComboSelection = 0x147;
    private const uint ListAdd = 0x180, ListClear = 0x184, ListSelect = 0x186, ListSelection = 0x188, ListTop = 0x18e, ListSetTop = 0x197;
    private const uint Child = 0x40000000, Visible = 0x10000000, TabStop = 0x10000, VScroll = 0x200000;
    [StructLayout(LayoutKind.Sequential)] private struct WindowClass
    {
        public uint Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu;
        public char* Name;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Message
    {
        public nint Window; public uint Id; public nuint W; public nint L; public uint Time; public int X, Y; public uint Private;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct ScrollInfo { public uint Size, Mask; public int Min, Max; public uint Page; public int Position, Track; }
    [StructLayout(LayoutKind.Sequential)] private struct Pair { public int A, B; }
    [StructLayout(LayoutKind.Sequential)] private struct CharFormat
    {
        public uint Size, Mask, Effects; public int Height, Offset; public uint Color; public byte Charset, Pitch; public fixed char Face[32];
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32", SetLastError = true)] private static extern ushort RegisterClassW(ref WindowClass cls);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool UnregisterClassW(string name, nint instance);
    [DllImport("user32")] private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowExW(uint exStyle, string cls, string text,
        uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32")] private static extern nint DefWindowProcW(nint window, uint message, nuint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint window, uint message, nuint w, nint l);
    [DllImport("user32")] private static extern nint SendMessageW(nint window, uint message, nint w, nint l);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] private static extern nint SendText(nint window, uint message, nint w, string text);
    [DllImport("user32")] private static extern int GetMessageW(out Message message, nint window, uint min, uint max);
    [DllImport("user32")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32")] private static extern nint DispatchMessageW(ref Message message);
    [DllImport("user32")] private static extern bool IsDialogMessageW(nint window, ref Message message);
    [DllImport("user32")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32")] private static extern short GetKeyState(int key);
    [DllImport("user32")] private static extern void PostQuitMessage(int code);
    [DllImport("user32")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] private static extern nint SetFocus(nint window);
    [DllImport("user32")] private static extern bool EnableWindow(nint window, bool enable);
    [DllImport("user32")] private static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32")] private static extern bool GetScrollInfo(nint window, int bar, ref ScrollInfo info);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32")] private static extern bool MoveWindow(nint window, int x, int y, int w, int h, bool repaint);
    [DllImport("user32")] private static extern nuint SetTimer(nint window, nuint id, uint ms, nint proc);
    [DllImport("user32")] private static extern bool InvalidateRect(nint window, nint rect, bool erase);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint window, string text);
    [DllImport("user32")] private static extern int GetWindowTextLengthW(nint window);
    [DllImport("user32")] private static extern int GetWindowTextW(nint window, char* text, int count);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int height, int width, int esc, int orientation, int weight,
        uint italic, uint underline, uint strike, uint charset, uint output, uint clip, uint quality, uint pitch, string face);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("imm32")] private static extern nint ImmGetContext(nint window);
    [DllImport("imm32")] private static extern int ImmGetCompositionStringW(nint context, uint index, nint buffer, uint length);
    [DllImport("imm32")] private static extern bool ImmReleaseContext(nint window, nint context);
    // Shared by the console and the inspector.
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern bool KillTimer(nint hwnd, nuint id);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int color);
    [DllImport("user32")] private static extern uint GetSysColor(int color);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref Pair point);
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
}
