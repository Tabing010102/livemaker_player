using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace LiveMaker.Player;

/// <summary>Loads a CUR from the VFS without extracting game assets. Owns all native cursor handles.</summary>
[SupportedOSPlatform("windows")]
public sealed class Win32Cursor : IDisposable
{
    private readonly nint window, previous;
    private readonly WndProc procedure;
    private readonly Dictionary<string, nint> cursors = new(StringComparer.OrdinalIgnoreCase);
    private nint current;
    public string Source { get; private set; } = "";
    public int LoadedCount => cursors.Count;
    private bool disposed;
    public Win32Cursor(nint window)
    {
        this.window = window; procedure = WindowProcedure;
        previous = SetWindowLongPtrW(window, -4, Marshal.GetFunctionPointerForDelegate(procedure));
        if (previous == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    public void Select(string source, Func<string, byte[]> read)
    {
        if (string.Equals(Source, source, StringComparison.OrdinalIgnoreCase)) return;
        if (source.Length == 0) current = 0;
        else
        {
            if (!cursors.TryGetValue(source, out current))
            {
                var resource = CursorResource(read(source));
                current = CreateIconFromResourceEx(resource, (uint)resource.Length, false, 0x30000, 0, 0, 0);
                if (current == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                cursors.Add(source, current);
            }
        }
        Source = source;
        SetCursor(current == 0 ? LoadCursorW(0, 32512) : current);
    }
    public static byte[] CursorResource(ReadOnlySpan<byte> file)
    {
        if (file.Length < 22 || BinaryPrimitives.ReadUInt16LittleEndian(file) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(file[2..]) != 2 || BinaryPrimitives.ReadUInt16LittleEndian(file[4..]) == 0)
            throw new InvalidDataException("Expected a Windows CUR directory.");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
        if (6 + 16L * count > file.Length) throw new InvalidDataException("Truncated CUR directory.");
        // The sample contains one 32x32 DIB. Select the largest entry for multi-image cursors.
        int entry = 6, largest = 0;
        for (int i = 0; i < count; i++)
        {
            int p = 6 + i * 16, size = (file[p] == 0 ? 256 : file[p]) * (file[p + 1] == 0 ? 256 : file[p + 1]);
            if (size > largest) { largest = size; entry = p; }
        }
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(file[(entry + 8)..]), offset = BinaryPrimitives.ReadUInt32LittleEndian(file[(entry + 12)..]);
        if (length == 0 || offset < 6 + 16L * count || (long)offset + length > file.Length) throw new InvalidDataException("Invalid CUR image range.");
        var result = new byte[checked((int)length + 4)];
        file.Slice(entry + 4, 4).CopyTo(result); // RT_CURSOR prepends the hotspot to the image resource.
        file.Slice((int)offset, (int)length).CopyTo(result.AsSpan(4));
        return result;
    }
    private nint WindowProcedure(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == 0x20 && ((long)lParam & 0xffff) == 1 && current != 0) { SetCursor(current); return 1; }
        return CallWindowProcW(previous, hwnd, message, wParam, lParam);
    }
    internal void Reset()
    {
        current = 0; Source = ""; SetCursor(LoadCursorW(0, 32512));
        foreach (var handle in cursors.Values) DestroyCursor(handle);
        cursors.Clear();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; SetWindowLongPtrW(window, -4, previous); Reset();
        GC.KeepAlive(procedure);
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WndProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] private static extern nint CallWindowProcW(nint proc, nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint CreateIconFromResourceEx(byte[] data, uint size, [MarshalAs(UnmanagedType.Bool)] bool icon, uint version, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint SetCursor(nint cursor);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32.dll")] private static extern bool DestroyCursor(nint cursor);
}
