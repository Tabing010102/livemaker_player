// User-operated Win32 client-area recorder. No runtime injection or input synthesis.
using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

public static class NativeCapture
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size, Flags; public IntPtr Cursor; public Point Position; }
    [StructLayout(LayoutKind.Sequential)] private struct IconInfo { public int Icon; public uint XHotspot, YHotspot; public IntPtr Mask, Color; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, SizeImage; public int XPels, YPels; public uint Used, Important;
    }
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int maximum);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int maximum);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, uint step, IntPtr brush, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint mode);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint first, uint lines, byte[] bits, ref BitmapInfo info, uint usage);

    public sealed class Observation
    {
        public int ClientWidth { get; set; } public int ClientHeight { get; set; }
        public int WindowWidth { get; set; } public int WindowHeight { get; set; }
        public uint Dpi { get; set; } public bool Foreground { get; set; }
        public long CursorHandle { get; set; } public bool CursorVisible { get; set; }
        public int ScreenX { get; set; } public int ScreenY { get; set; }
        public int ClientX { get; set; } public int ClientY { get; set; }
        public bool LeftDown { get; set; } public bool EnterDown { get; set; }
        public uint HotspotX { get; set; } public uint HotspotY { get; set; }
        public double DerivedScale { get; set; } public double DerivedViewportX { get; set; } public double DerivedViewportY { get; set; }
        public double DerivedLogicalX { get; set; } public double DerivedLogicalY { get; set; }
    }
    public static Observation Observe(IntPtr window) => Observe(window, 640, 480);
    // The original runtime is pre-2007 Delphi: a visible zero-size TApplication window owns the real game form,
    // so Process.MainWindowHandle selects the wrong window. Pick the largest visible non-dialog window instead.
    public static IntPtr GameWindow(int processId)
    {
        IntPtr best = IntPtr.Zero, dialog = IntPtr.Zero; long bestArea = 0, dialogArea = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint owner);
            if (owner != (uint)processId || !IsWindowVisible(window)) return true;
            var name = new StringBuilder(128); GetClassName(window, name, name.Capacity); string type = name.ToString();
            if (type == "TApplication" || !GetClientRect(window, out Rect client)) return true;
            long area = (long)client.Right * client.Bottom;
            if (type == "#32770") { if (area > dialogArea) { dialog = window; dialogArea = area; } }
            else if (area > bestArea) { best = window; bestArea = area; }
            return true;
        }, IntPtr.Zero);
        return best != IntPtr.Zero ? best : dialog;
    }
    public static IntPtr OwnedForeground(IntPtr window)
    {
        IntPtr foreground = GetForegroundWindow(); GetWindowThreadProcessId(window, out uint owner); GetWindowThreadProcessId(foreground, out uint active);
        return foreground != window && owner != 0 && owner == active ? foreground : IntPtr.Zero;
    }
    public static string Title(IntPtr window)
    { var text = new StringBuilder(1024); GetWindowText(window, text, text.Capacity); return text.ToString(); }
    public static bool IsDialog(IntPtr window)
    { var name = new StringBuilder(128); GetClassName(window, name, name.Capacity); return name.ToString() == "#32770"; }
    public sealed class PointWindow
    {
        public long Handle { get; init; }
        public uint ProcessId { get; init; }
        public string ClassName { get; init; } = "";
        public string Title { get; init; } = "";
    }
    public static PointWindow WindowAtScreenPoint(int x, int y)
    {
        var hit = WindowFromPoint(new Point { X = x, Y = y });
        if (hit == IntPtr.Zero) return new();
        GetWindowThreadProcessId(hit, out uint process);
        var cls = new StringBuilder(256); GetClassName(hit, cls, cls.Capacity);
        var title = new StringBuilder(1024); GetWindowText(hit, title, title.Capacity);
        return new() { Handle = hit.ToInt64(), ProcessId = process, ClassName = cls.ToString(), Title = title.ToString() };
    }
    public static Observation Observe(IntPtr window, int logicalWidth, int logicalHeight)
    {
        IntPtr awareness = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            GetClientRect(window, out Rect client); GetWindowRect(window, out Rect rect);
            var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() }; GetCursorInfo(ref cursor);
            var point = cursor.Position; ScreenToClient(window, ref point);
            uint x = 0, y = 0;
            if (GetIconInfo(cursor.Cursor, out IconInfo icon))
            { x = icon.XHotspot; y = icon.YHotspot; if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask); if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color); }
            double scale = Math.Max(0.0001, Math.Min(client.Right / (double)logicalWidth, client.Bottom / (double)logicalHeight));
            double vx = (client.Right - logicalWidth * scale) / 2, vy = (client.Bottom - logicalHeight * scale) / 2;
            return new Observation { ClientWidth = client.Right, ClientHeight = client.Bottom, WindowWidth = rect.Right - rect.Left, WindowHeight = rect.Bottom - rect.Top,
                Dpi = GetDpiForWindow(window), Foreground = GetForegroundWindow() == window, CursorHandle = cursor.Cursor.ToInt64(), CursorVisible = (cursor.Flags & 1) != 0,
                ScreenX = cursor.Position.X, ScreenY = cursor.Position.Y, ClientX = point.X, ClientY = point.Y, HotspotX = x, HotspotY = y,
                LeftDown = GetForegroundWindow() == window && GetAsyncKeyState(1) < 0, EnterDown = GetForegroundWindow() == window && GetAsyncKeyState(13) < 0,
                DerivedScale = scale, DerivedViewportX = vx, DerivedViewportY = vy, DerivedLogicalX = (point.X - vx) / scale, DerivedLogicalY = (point.Y - vy) / scale };
        }
        finally { if (awareness != IntPtr.Zero) SetThreadDpiAwarenessContext(awareness); }
    }

    public static byte[] Capture(IntPtr window) => Capture(window, false);
    public static byte[] CaptureWindow(IntPtr window) => Capture(window, true);
    private static byte[] Capture(IntPtr window, bool frame)
    {
        IntPtr awareness = SetThreadDpiAwarenessContext(new IntPtr(-4));
        IntPtr dc = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            bool valid = frame ? GetWindowRect(window, out Rect rect) : GetClientRect(window, out rect);
            int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
            if (!valid || width <= 0 || height <= 0) throw new IOException("No window area (minimized or closed).");
            if (width > 8192 || height > 8192) throw new IOException("Unexpected client dimensions.");
            dc = frame ? GetWindowDC(window) : GetDC(window); memory = CreateCompatibleDC(dc); bitmap = CreateCompatibleBitmap(dc, width, height);
            if (dc == IntPtr.Zero || memory == IntPtr.Zero || bitmap == IntPtr.Zero) throw new IOException("GDI allocation failed.");
            old = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, dc, 0, 0, 0x40CC0020)) throw new IOException("Client capture failed.");
            var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
            if (GetCursorInfo(ref cursor) && (cursor.Flags & 1) != 0 && GetIconInfo(cursor.Cursor, out IconInfo icon))
            {
                try
                {
                    var position = cursor.Position;
                    if (frame) { position.X -= rect.Left; position.Y -= rect.Top; } else ScreenToClient(window, ref position);
                    DrawIconEx(memory, position.X - (int)icon.XHotspot, position.Y - (int)icon.YHotspot, cursor.Cursor, 0, 0, 0, IntPtr.Zero, 3);
                }
                finally { if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask); if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color); }
            }
            SelectObject(memory, old); old = IntPtr.Zero;
            var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            byte[] pixels = new byte[checked(width * height * 4)];
            if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref info, 0) != height) throw new IOException("Pixel read failed.");
            using var png = new MemoryStream(); png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            using var header = new MemoryStream(); U32(header, (uint)width); U32(header, (uint)height); header.Write(new byte[] { 8, 2, 0, 0, 0 }); Chunk(png, "IHDR", header.ToArray());
            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
            {
                byte[] row = new byte[1 + width * 3];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    { int p = (y * width + x) * 4, q = 1 + x * 3; row[q] = pixels[p + 2]; row[q + 1] = pixels[p + 1]; row[q + 2] = pixels[p]; }
                    zlib.Write(row);
                }
            }
            Chunk(png, "IDAT", compressed.ToArray()); Chunk(png, "IEND", Array.Empty<byte>()); return png.ToArray();
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(memory, old);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (dc != IntPtr.Zero) ReleaseDC(window, dc);
            if (awareness != IntPtr.Zero) SetThreadDpiAwarenessContext(awareness);
        }
    }
    // Client-area BGRA pixels read the same way as Capture (BitBlt + GetDIBits), without the cursor overlay.
    public static byte[] ClientPixels(IntPtr window, out int width, out int height)
    {
        IntPtr awareness = SetThreadDpiAwarenessContext(new IntPtr(-4));
        IntPtr dc = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            if (!GetClientRect(window, out Rect rect)) throw new IOException("No window area (minimized or closed).");
            width = rect.Right - rect.Left; height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0 || width > 8192 || height > 8192) throw new IOException("Unexpected client dimensions.");
            dc = GetDC(window); memory = CreateCompatibleDC(dc); bitmap = CreateCompatibleBitmap(dc, width, height);
            if (dc == IntPtr.Zero || memory == IntPtr.Zero || bitmap == IntPtr.Zero) throw new IOException("GDI allocation failed.");
            old = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, dc, 0, 0, 0x40CC0020)) throw new IOException("Client capture failed.");
            SelectObject(memory, old); old = IntPtr.Zero;
            var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            byte[] pixels = new byte[checked(width * height * 4)];
            if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref info, 0) != height) throw new IOException("Pixel read failed.");
            return pixels;
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(memory, old);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (dc != IntPtr.Zero) ReleaseDC(window, dc);
            if (awareness != IntPtr.Zero) SetThreadDpiAwarenessContext(awareness);
        }
    }
    private static void U32(Stream stream, uint value) => stream.Write(new byte[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });
    private static void Chunk(Stream stream, string name, byte[] bytes)
    {
        U32(stream, (uint)bytes.Length); byte[] type = Encoding.ASCII.GetBytes(name); stream.Write(type); stream.Write(bytes); uint crc = 0xFFFFFFFF;
        foreach (byte b in type) crc = Crc(crc, b);
        foreach (byte b in bytes) crc = Crc(crc, b);
        U32(stream, crc ^ 0xFFFFFFFF);
    }
    private static uint Crc(uint crc, byte value)
    { crc ^= value; for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xEDB88320U); return crc; }
}
