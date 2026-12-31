using System.Runtime.InteropServices;

namespace LiveMaker.Player.Shell;

internal static unsafe partial class Win32Theme
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect(int left, int top, int right, int bottom)
    { public int Left = left, Top = top, Right = right, Bottom = bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point(int x, int y) { public int X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)] private struct Paint
    { public nint Dc; public int Erase; public Rect Dirty; public int Restore, IncUpdate; public fixed byte Reserved[32]; }
    [StructLayout(LayoutKind.Sequential)] private struct ComboInfo
    { public int Size; public Rect ItemBounds, Button; public int State; public nint Combo, Item, List; }
    [StructLayout(LayoutKind.Sequential)] private struct HeaderItem
    {
        public uint Mask; public int Width; public char* Text; public nint Bitmap; public int Capacity, Format;
        public nint Param; public int Image, Order, Type; public nint Filter; public uint State;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BarInfo
    { public int Size; public Rect Bounds; public nint Menu, Popup; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct MenuInfo { public nint Handle, Dc; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct MenuDraw
    {
        // DRAWITEMSTRUCT followed by UAHMENU and the leading index of UAHMENUITEM.
        public uint Type, Id, Item, Action, State; public nint Window, Dc; public Rect Bounds; public nuint Data;
        public MenuInfo Menu; public int Position;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint LoadLibraryW(string name);
    [DllImport("kernel32", ExactSpelling = true)] private static extern nint GetProcAddress(nint module, nint ordinal);
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint hwnd, int key, ref int value, int size);
    [DllImport("uxtheme", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int SetWindowTheme(nint h, string? name, string? list);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint h, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool GetWindowSubclass(nint h, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc, nuint id, out nuint data);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint h, uint msg, nuint w, nint l);
    [DllImport("user32")] private static extern nint DefWindowProcW(nint h, uint msg, nuint w, nint l);
    [DllImport("user32")] private static extern nint SendMessageW(nint h, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool EnumChildWindows(nint h, delegate* unmanaged[Stdcall]<nint, nint, int> callback, nint parameter);
    [DllImport("user32")] private static extern nint SetClassLongPtrW(nint h, int index, nint value);
    [DllImport("user32")] private static extern uint SetClassLongW(nint h, int index, uint value);
    [DllImport("user32")] private static extern int GetClassNameW(nint h, char* text, int length);
    [DllImport("user32")] private static extern int GetWindowLongW(nint h, int index);
    [DllImport("user32")] private static extern int SetWindowLongW(nint h, int index, int value);
    [DllImport("user32")] private static extern int GetWindowTextW(nint h, char* text, int length);
    [DllImport("user32")] private static extern bool GetComboBoxInfo(nint h, ref ComboInfo info);
    [DllImport("user32")] private static extern nint GetParent(nint h);
    [DllImport("user32")] private static extern nint GetFocus();
    [DllImport("user32")] private static extern nint GetCapture();
    [DllImport("user32")] private static extern nint GetActiveWindow();
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint h);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int index);
    [DllImport("user32")] private static extern uint GetSysColor(int index);
    [DllImport("user32")] private static extern bool GetClientRect(nint h, out Rect rect);
    [DllImport("user32")] private static extern bool GetWindowRect(nint h, out Rect rect);
    [DllImport("user32")] private static extern bool ClientToScreen(nint h, ref Point point);
    [DllImport("user32")] private static extern bool RedrawWindow(nint h, nint rect, nint region, uint flags);
    [DllImport("user32")] private static extern nint BeginPaint(nint h, out Paint paint);
    [DllImport("user32")] private static extern bool EndPaint(nint h, ref Paint paint);
    [DllImport("user32")] private static extern nint GetWindowDC(nint h);
    [DllImport("user32")] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport("user32")] private static extern int FillRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32")] private static extern int FrameRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32")] private static extern bool DrawFocusRect(nint dc, ref Rect rect);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int DrawTextW(nint dc, string text, int length, ref Rect rect, uint flags);
    [DllImport("user32")] private static extern nint GetMenu(nint h);
    [DllImport("user32")] private static extern bool GetMenuBarInfo(nint h, int obj, int item, ref BarInfo info);
    [DllImport("user32")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32")] private static extern bool GetMenuItemRect(nint h, nint menu, int index, out Rect rect);
    [DllImport("user32")] private static extern uint GetMenuState(nint menu, int index, uint flags);
    [DllImport("user32")] private static extern int GetMenuStringW(nint menu, int index, char* text, int size, uint flags);
    [DllImport("gdi32")] private static extern int SaveDC(nint dc);
    [DllImport("gdi32")] private static extern int ExcludeClipRect(nint dc, int left, int top, int right, int bottom);
    [DllImport("gdi32")] private static extern bool RestoreDC(nint dc, int state);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern nint GetStockObject(int index);
    [DllImport("gdi32")] private static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32")] private static extern nint CreatePen(int style, int width, uint color);
    [DllImport("gdi32")] private static extern bool Polyline(nint dc, Point* points, int count);
    [DllImport("gdi32")] private static extern bool Polygon(nint dc, Point* points, int count);
    [DllImport("gdi32")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32")] private static extern uint SetBkColor(nint dc, uint color);
    [DllImport("gdi32")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Point size);
}
