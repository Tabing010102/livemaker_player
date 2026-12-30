using System.Runtime.InteropServices;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32Launcher
{
    [StructLayout(LayoutKind.Sequential)] private struct WindowClass
    {
        public uint Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> Proc; public int Extra, WindowExtra;
        public nint Instance, Icon, Cursor, Brush, Menu; public char* Name;
    }
    [StructLayout(LayoutKind.Sequential)] private struct MinMax { public PathNative.Point Reserved, MaxSize, MaxPos, MinTrack, MaxTrack; }
    [StructLayout(LayoutKind.Sequential)] private struct Header { public nint Window, Id; public int Code; }
    [StructLayout(LayoutKind.Sequential)] private struct ListDraw
    { public Header Header; public uint Stage; public nint Dc; public PathNative.Rect Rect; public nuint Item; public uint State; public nint Param; public uint Color, Background; }
    [StructLayout(LayoutKind.Sequential)] private struct Column
    { public uint Mask; public int Format, Width; public char* Text; public int Capacity, Sub, Image, Order, MinWidth, DefaultWidth, IdealWidth; }
    [StructLayout(LayoutKind.Sequential)] private struct HeaderItem
    { public uint Mask; public int Width; public char* Text, Bitmap; public int Capacity, Format; public nint Param; public int Image, Order; public uint Type; public nint Filter; public uint State; }
    [StructLayout(LayoutKind.Sequential)] private struct Item
    { public uint Mask; public int Row, Sub; public uint State, StateMask; public char* Text; public int Capacity, Image; public nint Param; public int Indent, Group; public uint Count; public nint Columns, Formats; public int GroupIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct HitInfo
    { public PathNative.Point Point; public uint Flags; public int Item, Sub, Group; }
    [DllImport("comctl32")] private static extern bool InitCommonControlsEx(ref PathNative.Point init);
    [DllImport("uxtheme", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(nint hwnd, string app, string? id);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32", SetLastError = true)] private static extern ushort RegisterClassW(ref WindowClass cls);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool UnregisterClassW(string cls, nint instance);
    [DllImport("user32")] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32")] private static extern nint LoadCursorW(nint instance, nint resource);
    [DllImport("user32")] private static extern nint LoadIconW(nint instance, nint resource);
    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);
    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern uint ExtractIconExW(string path, int index, out nint large, out nint small, uint count);
    [DllImport("shell32")] private static extern void DragAcceptFiles(nint hwnd, bool accept);
    [DllImport("shell32")] private static extern uint DragQueryFileW(nuint drop, uint index, char* path, uint size);
    [DllImport("shell32")] private static extern void DragFinish(nuint drop);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32")] private static extern bool AdjustWindowRectExForDpi(ref PathNative.Rect rect, uint style, bool menu, uint ex, uint dpi);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfoW(uint action, uint parameter, out PathNative.Rect rect, uint flags);
    [DllImport("user32")] private static extern bool ShowWindow(nint hwnd, int show);
    [DllImport("user32")] private static extern bool EnableWindow(nint hwnd, bool enable);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out PathNative.Rect rect);
    [DllImport("user32")] private static extern bool IsDialogMessageW(nint hwnd, ref PathNative.Message msg);
    [DllImport("user32")] private static extern short GetKeyState(int key);
    [DllImport("user32")] private static extern nint SetFocus(nint hwnd);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool ScreenToClient(nint hwnd, ref PathNative.Point point);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref PathNative.Point point);
    [DllImport("user32")] private static extern nint GetFocus();
    [DllImport("user32")] private static extern bool IsChild(nint parent, nint child);
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32")] private static extern bool CheckMenuRadioItem(nint menu, uint first, uint last, uint selected, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint parameters);
    [DllImport("user32")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32")] private static extern bool CloseClipboard();
    [DllImport("user32")] private static extern bool EmptyClipboard();
    [DllImport("user32")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("kernel32")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32")] private static extern nint GlobalFree(nint memory);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string s);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int index);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int DrawTextW(nint dc, string text, int count, ref PathNative.Rect rect, uint flags);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32")] private static extern void PostQuitMessage(int code);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int height, int width, int esc, int orientation, int weight, uint italic, uint underline, uint strike, uint charset, uint output, uint clip, uint quality, uint pitch, string face);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string value, int count, out PathNative.Point size);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32")] private static extern uint SetBkColor(nint dc, uint color);
    [DllImport("imm32")] private static extern nint ImmGetContext(nint window);
    [DllImport("imm32")] private static extern int ImmGetCompositionStringW(nint context, uint index, nint buffer, uint length);
    [DllImport("imm32")] private static extern bool ImmReleaseContext(nint window, nint context);
}
