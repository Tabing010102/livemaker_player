using System.Runtime.InteropServices;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player;

public static class WindowSizing
{
    public static IReadOnlyList<double> Scales { get; } = Array.AsReadOnly(new[] { .5, .75, 1, 1.5, 2 });
    public static (int Width, int Height) Size(int width, int height, double scale, double dpi = 1) =>
        (Math.Max(1, checked((int)Math.Round(width * scale * dpi))), Math.Max(1, checked((int)Math.Round(height * scale * dpi))));

    internal static double Fit(int width, int height, double desired, double dpi, int clientWidth, int clientHeight)
    {
        foreach (double s in Scales.Reverse())
        {
            var size = Size(width, height, s, dpi);
            if (s <= desired && size.Width <= clientWidth && size.Height <= clientHeight) return s;
        }
        return Scales[0];
    }

    // Before GLFW creates its window it uses the primary monitor. Recheck the actual monitor and
    // decoration sizes before the first presentation; a saved choice may come from a larger display.
    internal static double FitSaved(int width, int height, double desired, nint window = 0, double dpi = 1)
    {
        if (!OperatingSystem.IsWindows()) return desired;
        var m = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(window, window == 0 ? 1u : 2u), ref m)) return desired;
        int w = m.Work.Right - m.Work.Left, h = m.Work.Bottom - m.Work.Top;
        if (window != 0 && PathNative.GetWindowRect(window, out var outer) && GetClientRect(window, out var inner))
        { w -= outer.Right - outer.Left - inner.Right; h -= outer.Bottom - outer.Top - inner.Bottom; }
        else
        {
            uint nativeDpi = GetDpiForSystem(); dpi = nativeDpi / 96d;
            var r = new PathNative.Rect(); AdjustWindowRectExForDpi(ref r, 0x00cf0000, false, 0, nativeDpi); // WS_OVERLAPPEDWINDOW
            w -= r.Right - r.Left; h -= r.Bottom - r.Top;
        }
        return Fit(width, height, desired, dpi, w, h);
    }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public PathNative.Rect Monitor, Work; public uint Flags; }
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32", ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32")] private static extern bool GetClientRect(nint window, out PathNative.Rect rect);
    [DllImport("user32")] private static extern uint GetDpiForSystem();
    [DllImport("user32")] private static extern bool AdjustWindowRectExForDpi(ref PathNative.Rect rect, uint style, bool menu, uint ex, uint dpi);
}
