// User-operated Win32 client-area recorder. No runtime injection or input synthesis.
using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

public static class NativeCapture
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, SizeImage; public int XPels, YPels; public uint Used, Important;
    }
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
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

    public static byte[] Capture(IntPtr window)
    {
        IntPtr awareness = SetThreadDpiAwarenessContext(new IntPtr(-4));
        IntPtr dc = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            if (!GetClientRect(window, out Rect rect) || rect.Right <= 0 || rect.Bottom <= 0) throw new IOException("No client area (minimized or closed).");
            int width = rect.Right, height = rect.Bottom;
            if (width > 8192 || height > 8192) throw new IOException("Unexpected client dimensions.");
            dc = GetDC(window); memory = CreateCompatibleDC(dc); bitmap = CreateCompatibleBitmap(dc, width, height);
            if (dc == IntPtr.Zero || memory == IntPtr.Zero || bitmap == IntPtr.Zero) throw new IOException("GDI allocation failed.");
            old = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, dc, 0, 0, 0x40CC0020)) throw new IOException("Client capture failed.");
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
