using System.Runtime.InteropServices;

namespace LiveMaker.Player.Shell;

internal static partial class PathNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Message { public nint Window; public uint Id; public nuint W; public nint L; public uint Time; public Point Point; public uint Private; }
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern nint CreateWindowExW(uint ex, string cls, string text, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32")] internal static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32")] internal static extern bool PostMessageW(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] internal static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32")] internal static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] internal static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] internal static extern int GetMessageW(out Message msg, nint window, uint min, uint max);
    [DllImport("user32")] internal static extern bool TranslateMessage(ref Message msg);
    [DllImport("user32")] internal static extern nint DispatchMessageW(ref Message msg);
    [DllImport("user32", CharSet = CharSet.Unicode)] internal static extern int MessageBoxW(nint hwnd, string text, string title, uint type);
}
