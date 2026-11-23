using System.Runtime.InteropServices;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private const uint Lv = 0x1000, LvCount = Lv + 47, LvNext = Lv + 12, LvTop = Lv + 39, LvPage = Lv + 40,
        LvSetState = Lv + 43, LvScroll = Lv + 20, LvEnsure = Lv + 19, LvHeader = Lv + 31, LvHit = Lv + 57;
    private const uint BrowserUpdate = 0x8051, WmNotify = 0x4e, WmDrawItem = 0x2b, WmMeasureItem = 0x2c, WmContextMenu = 0x7b;
    private const int DispInfo = -177, CacheHint = -113, ItemChanged = -101, ColumnClicked = -108, CustomDraw = -12;

    [StructLayout(LayoutKind.Sequential)] private struct NotifyHeader { public nint From, Id; public int Code; }
    [StructLayout(LayoutKind.Sequential)] private struct LvItem
    {
        public uint Mask; public int Item, Sub; public uint State, StateMask; public char* Text; public int Capacity, Image;
        public nint Param; public int Indent, Group; public uint ColumnCount; public nint Columns, Formats; public int GroupIndex;
    }
    [StructLayout(LayoutKind.Sequential)] private struct DisplayInfo { public NotifyHeader Header; public LvItem Item; }
    [StructLayout(LayoutKind.Sequential)] private struct ListNotification { public NotifyHeader Header; public int Item, Sub; public uint NewState, OldState, Changed; public Pair Point; public nint Param; }
    [StructLayout(LayoutKind.Sequential)] private struct ColumnInfo { public uint Mask; public int Format, Width; public char* Text; public int Cap, Sub, Image, Order, MinWidth, DefaultWidth, IdealWidth; }
    [StructLayout(LayoutKind.Sequential)] private struct HeaderItem { public uint Mask; public int Width; public nint Text, Bitmap; public int Cap, Format; public nint Param; public int Image, Order; public uint Type; public nint Filter; public uint State; }
    [StructLayout(LayoutKind.Sequential)] private struct HitInfo { public Pair Point; public uint Flags; public int Item, Sub, Group; }
    [StructLayout(LayoutKind.Sequential)] private struct DrawBase { public NotifyHeader Header; public uint Stage; public nint Dc; public Rect Rect; public nuint Item; public uint State; public nint Param; }
    [StructLayout(LayoutKind.Sequential)] private struct ListDraw { public DrawBase Draw; public uint Color, Background; public int Sub; }
    [StructLayout(LayoutKind.Sequential)] private struct DrawItem { public uint Type, Id, Item, Action, State; public nint Window, Dc; public Rect Rect; public nuint Data; }
    [StructLayout(LayoutKind.Sequential)] private struct MeasureItem { public uint Type, Id, Item, Width, Height; public nuint Data; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMax { public Pair Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack; }

    [DllImport("comctl32")] private static extern bool InitCommonControlsEx(ref Pair init);
    [DllImport("uxtheme", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(nint window, string? app, string? id);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern bool KillTimer(nint hwnd, nuint id);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int color);
    [DllImport("user32")] private static extern uint GetSysColor(int color);
    [DllImport("user32")] private static extern int FillRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int DrawTextW(nint dc, string text, int length, ref Rect rect, uint flags);
    [DllImport("gdi32")] private static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("user32")] private static extern bool ScreenToClient(nint hwnd, ref Pair point);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref Pair point);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32")] private static extern bool CloseClipboard();
    [DllImport("user32")] private static extern bool EmptyClipboard();
    [DllImport("user32")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("kernel32")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32")] private static extern nint GlobalFree(nint memory);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);

    private void CopyInspectorText(string text)
    {
        if (!OpenClipboard(editor)) return;
        nint memory = 0;
        try
        {
            memory = GlobalAlloc(2, (nuint)((text.Length + 1) * 2)); if (memory == 0) return;
            var dest = (char*)GlobalLock(memory); if (dest == null) return;
            text.AsSpan().CopyTo(new Span<char>(dest, text.Length)); dest[text.Length] = '\0'; GlobalUnlock(memory);
            if (EmptyClipboard() && SetClipboardData(13, memory) != 0) memory = 0;
        }
        finally { if (memory != 0) GlobalFree(memory); CloseClipboard(); }
    }
}
