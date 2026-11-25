using System.Runtime.InteropServices;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32FontDialog
{
    private const uint WmSize = 5, WmClose = 0x10, WmMinMax = 0x24, WmDraw = 0x2b, WmMeasure = 0x2c,
        WmCommand = 0x111, WmTimer = 0x113, WmDpi = 0x2e0, WmSetFont = 0x30, WmRedraw = 0xb, Wake = 0x8031;
    private const uint TopStyle = 0xc00000 | 0x80000 | 0x40000, Child = 0x40000000, Visible = 0x10000000, Tab = 0x10000;
    private const int WindowColor = 5, WindowText = 8, Highlight = 13, HighlightText = 14, Shadow = 16, GrayText = 17, Light = 22;
    private const uint LbAdd = 0x180, LbReset = 0x184, LbSelect = 0x186, LbSelection = 0x188, LbSetTop = 0x197,
        LbItemRect = 0x198, LbFromPoint = 0x1a9, BmGetCheck = 0xf0, BmSetCheck = 0xf1, EmCue = 0x1501;
    internal const int SearchId = 101, FilterId = 102, ListId = 103, LiveId = 104, RestoreId = 105, OkId = 1, CancelId = 2;
    private const int CountId = 106, PreviewLabelId = 107, PreviewId = 108;
    internal const int ScaleId = 110;
    private const int ScaleLabelId = 109, SpinId = 111, PercentId = 112;
    private const uint SetBuddy = 0x469, SetAccel = 0x46b, SetRange32 = 0x46f, SetPos32 = 0x471;
    private const nuint SearchTimer = 1, PreviewTimer = 2, ScaleTimer = 3;

    [StructLayout(LayoutKind.Sequential)] private struct WindowClass
    {
        public uint Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu;
        public char* Name;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Message
    { public nint Window; public uint Id; public nuint W; public nint L; public uint Time; public int X, Y; public uint Private; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMax { public Point Reserved, MaxSize, MaxPos, MinTrack, MaxTrack; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect(int left, int top, int right, int bottom)
    { public int Left = left, Top = top, Right = right, Bottom = bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct DrawItem
    { public uint Type, Id, Index, Action, State; public nint Window, Dc; public Rect Bounds; public nuint Data; }
    [StructLayout(LayoutKind.Sequential)] private struct MeasureItem
    { public uint Type, Id, Index, Width, Height; public nuint Data; }
    [StructLayout(LayoutKind.Sequential)] private struct GlyphMetrics { public uint Width, Height; public Point Origin; public short CellX, CellY; }
    [StructLayout(LayoutKind.Sequential)] private struct Mat2 { public int M11, M12, M21, M22; } // Win32 FIXED (16.16)
    [StructLayout(LayoutKind.Sequential)] private struct UpDownAccel { public uint Seconds, Increment; }
    [StructLayout(LayoutKind.Sequential)] private struct NotifyHeader { public nint Control; public nuint Id; public int Code; }
    [StructLayout(LayoutKind.Sequential)] private struct UpDownNotification { public NotifyHeader Header; public int Position, Delta; }
    [StructLayout(LayoutKind.Sequential)] private struct CommonControls { public int Size, Classes; }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32", SetLastError = true)] private static extern ushort RegisterClassW(ref WindowClass cls);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool UnregisterClassW(string cls, nint instance);
    [DllImport("user32")] private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowExW(uint ex, string cls, string caption, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32")] private static extern nint DefWindowProcW(nint hwnd, uint message, nuint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint message, nuint w, nint l);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] private static extern nint SendText(nint hwnd, uint message, nint w, string value);
    [DllImport("user32")] private static extern int GetMessageW(out Message message, nint window, uint min, uint max);
    [DllImport("user32")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32")] private static extern nint DispatchMessageW(ref Message message);
    [DllImport("user32")] private static extern bool IsDialogMessageW(nint window, ref Message message);
    [DllImport("user32")] private static extern void PostQuitMessage(int code);
    [DllImport("user32")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] private static extern nint SetFocus(nint hwnd);
    [DllImport("user32")] private static extern nint GetFocus();
    [DllImport("user32")] private static extern short GetKeyState(int key);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32")] private static extern bool AdjustWindowRectExForDpi(ref Rect rect, uint style, bool menu, uint ex, uint dpi);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern bool MoveWindow(nint hwnd, int x, int y, int w, int h, bool repaint);
    [DllImport("user32")] private static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32")] private static extern nuint SetTimer(nint hwnd, nuint id, uint interval, nint callback);
    [DllImport("user32")] private static extern bool KillTimer(nint hwnd, nuint id);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string text);
    [DllImport("user32")] private static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32")] private static extern int GetWindowTextW(nint hwnd, char* text, int length);
    [DllImport("imm32")] private static extern nint ImmGetContext(nint window);
    [DllImport("imm32")] private static extern int ImmGetCompositionStringW(nint context, uint index, nint buffer, uint length);
    [DllImport("imm32")] private static extern bool ImmReleaseContext(nint window, nint context);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("comctl32")] private static extern bool InitCommonControlsEx(ref CommonControls controls);

    [DllImport("user32")] private static extern nint GetDC(nint window);
    [DllImport("user32")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int height, int width, int esc, int orientation, int weight,
        uint italic, uint underline, uint strike, uint charset, uint output, uint clip, uint quality, uint pitch, string face);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern int GetTextFaceW(nint dc, int count, char* name);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern uint GetGlyphIndicesW(nint dc, string text, int length, ushort* indices, uint flags);
    [DllImport("gdi32")] private static extern uint GetFontData(nint dc, uint tag, uint offset, byte* data, uint size);
    [DllImport("gdi32")] private static extern uint GetGlyphOutlineW(nint dc, uint character, uint format, out GlyphMetrics metrics, uint size, nint buffer, ref Mat2 matrix);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern int AddFontResourceExW(string file, uint flags, nint reserved);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool RemoveFontResourceExW(string file, uint flags, nint reserved);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Point size);
    [DllImport("gdi32")] private static extern uint SetTextColor(nint dc, uint rgb);
    [DllImport("gdi32")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32")] private static extern int SaveDC(nint dc);
    [DllImport("gdi32")] private static extern bool RestoreDC(nint dc, int id);
    [DllImport("user32")] private static extern uint GetSysColor(int index);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int index);
    [DllImport("user32")] private static extern int FillRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32")] private static extern int FrameRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32")] private static extern bool DrawFocusRect(nint dc, ref Rect rect);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int DrawTextW(nint dc, string text, int length, ref Rect rect, uint format);
}
