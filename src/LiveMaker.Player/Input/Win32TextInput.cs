using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Input;

/// <summary>Window-thread owned Unicode commit queue and IMM preedit; no fixed per-frame cap.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class Win32TextInput : IDisposable
{
    private readonly nint window, previous;
    private readonly WndProc procedure;
    private readonly StringBuilder committed = new();
    private Point caret;
    private Rect area;
    private bool positioning, disposed;
    private (string? Name, int Mode, bool ReadOnly)? inputMode;
    internal Win32ConsoleShortcut? ConsoleShortcut { private get; init; }
    internal Action? RequestRepaint { private get; init; }
    private bool screenshot;
    internal bool TakeScreenshotPress() { bool pressed = screenshot; screenshot = false; return pressed; }
    public string Composition { get; private set; } = "";
    internal bool Composing { get; private set; }
    public int CompositionCursor { get; private set; }
    public Exception? LastError { get; private set; }

    public Win32TextInput(nint hwnd)
    {
        if (hwnd == 0) throw new ArgumentException("Expected HWND.", nameof(hwnd));
        window = hwnd; procedure = WindowProcedure;
        previous = SetWindowLongPtrW(window, -4, Marshal.GetFunctionPointerForDelegate(procedure));
        if (previous == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        CreateCaret(window, 0, 1, 24);
    }

    public string DrainCommittedText()
    {
        int length = committed.Length;
        // A surrogate pair may span frames; never emit an orphaned high surrogate.
        if (length > 0 && char.IsHighSurrogate(committed[length - 1])) length--;
        string text = committed.ToString(0, length);
        committed.Remove(0, length);
        return text;
    }
    public void SetInputMode(string? name, int mode, bool readOnly)
    {
        var next = (name, mode, readOnly);
        if (inputMode == next) return;
        if (inputMode?.Name is { } previousName) requestedOpen[previousName] = GetOpened(previousName);
        inputMode = next; Composition = ""; CompositionCursor = 0; Composing = false; committed.Clear();
        bool enabled = name is not null && !readOnly && mode != 0;
        ImmAssociateContextEx(window, 0, enabled ? 0x10u : 0u); // IACE_DEFAULT restores this HWND's default context.
        if (!enabled) return;
        nint context = ImmGetContext(window);
        if (context == 0) return;
        try
        {
            if (requestedOpen.TryGetValue(name!, out var opened)) ImmSetOpenStatus(context, opened);
            else if (mode != 3) ImmSetOpenStatus(context, mode != 1);
            if (mode >= 4 && ImmGetConversionStatus(context, out uint conversion, out uint sentence))
            {
                uint flags = mode switch { 5 => 8u, 6 => 9u, 7 => 3u, 8 => 11u, 9 => 1u, 10 => 1u, 11 => 9u, _ => 0u };
                ImmSetConversionStatus(context, (conversion & ~0xbu) | flags, sentence);
            }
        }
        finally { ImmReleaseContext(window, context); }
    }

    public void SetCaret(Vector2 logical, float logicalHeight, Viewport viewport, int framebufferWidth, int framebufferHeight)
    {
        GetClientRect(window, out var client);
        Vector2 pixel = viewport.ToOutput(logical);
        float sx = (float)client.Right / Math.Max(1, framebufferWidth), sy = (float)client.Bottom / Math.Max(1, framebufferHeight);
        caret = new((int)MathF.Round(pixel.X * sx), (int)MathF.Round(pixel.Y * sy));
        area = new() { Left = caret.X, Top = caret.Y, Right = client.Right, Bottom = caret.Y + Math.Max(1, (int)MathF.Round(logicalHeight * viewport.Scale * sy)) };
        PositionIme();
    }

    private nint WindowProcedure(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        try
        {
            // Observe damage and input without consuming messages meant for GLFW or IMM.
            // PAINT, SIZE, SHOWWINDOW, ACTIVATE, DISPLAYCHANGE, DPICHANGED, EXITSIZEMOVE, DWMCOMPOSITIONCHANGED.
            if (message is 0x000f or 0x0005 or 0x0018 or 0x0006 or 0x007e or 0x02e0 or 0x0232 or 0x031e
                or >= 0x100 and <= 0x109 or >= 0x201 and <= 0x20e or 0x233) // keyboard, buttons/wheel, drop
                RequestRepaint?.Invoke();
            if (ConsoleShortcut?.Consume(message, wParam, lParam) == true) return 0;
            if (wParam == 0x7b && message is 0x100 or 0x101 or 0x104 or 0x105) // VK_F12: before GLFW/raylib's hard-coded native screenshot
            { if (message is 0x100 or 0x104 && (lParam & (1 << 30)) == 0) screenshot = true; return 0; }
            switch (message)
            {
                case 0x1a or 0x31a: Shell.Win32Theme.SystemMessage(message, wParam, lParam); break;
                case 0x102: committed.Append((char)wParam); break; // WM_CHAR
                case 0x109: // WM_UNICHAR
                    if (wParam == 0xffff) return 1;
                    if (wParam <= 0x10ffff && Rune.IsValid((int)wParam)) committed.Append(new Rune((int)wParam).ToString());
                    return 0;
                case 0x281: lParam = (nint)((long)lParam & ~0x80000000L); break; // Suppress native composition UI.
                case 0x10d: Composing = true; PositionIme(); return 0;
                case 0x10e: Composing = false; Composition = ""; CompositionCursor = 0; return 0;
                case 0x286: return 0; // WM_IME_CHAR is superseded by GCS_RESULTSTR.
                case 0x10f:
                    nint context = ImmGetContext(hwnd);
                    if (context != 0)
                    {
                        try
                        {
                            if (((long)lParam & 8) != 0) Composition = ReadComposition(context, 8);
                            if (((long)lParam & 0x800) != 0) { committed.Append(ReadComposition(context, 0x800)); Composition = ""; }
                            CompositionCursor = Math.Max(0, ImmGetCompositionStringW(context, 0x80, null, 0));
                        }
                        finally { ImmReleaseContext(hwnd, context); }
                    }
                    // Not forwarding prevents DefWindowProc from generating duplicate WM_CHAR commits.
                    return 0;
            }
        }
        catch (Exception exception) { LastError = exception; }
        return CallWindowProcW(previous, hwnd, message, wParam, lParam);
    }

    private static string ReadComposition(nint context, uint index)
    {
        int size = ImmGetCompositionStringW(context, index, null, 0);
        if (size <= 0) return "";
        byte[] bytes = new byte[size];
        int copied = ImmGetCompositionStringW(context, index, bytes, (uint)size);
        return copied > 0 ? Encoding.Unicode.GetString(bytes, 0, copied) : "";
    }
    private void PositionIme()
    {
        if (positioning) return;
        positioning = true;
        try
        {
            SetCaretPos(caret.X, caret.Y);
            nint context = ImmGetContext(window);
            if (context == 0) return;
            try
            {
                var composition = new CompositionForm { Style = 1, Current = caret, Area = area };
                var candidate = new CandidateForm { Style = 0x80, Current = caret, Area = area };
                ImmSetCompositionWindow(context, ref composition); ImmSetCandidateWindow(context, ref candidate);
            }
            finally { ImmReleaseContext(window, context); }
        }
        finally { positioning = false; }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; ImmAssociateContextEx(window, 0, 0x10); SetWindowLongPtrW(window, -4, previous); DestroyCaret();
        GC.KeepAlive(procedure);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point(int x, int y) { public int X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct CompositionForm { public uint Style; public Point Current; public Rect Area; }
    [StructLayout(LayoutKind.Sequential)] private struct CandidateForm { public uint Index, Style; public Point Current; public Rect Area; }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WndProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] private static extern nint CallWindowProcW(nint proc, nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool CreateCaret(nint hwnd, nint bitmap, int width, int height);
    [DllImport("user32.dll")] private static extern bool SetCaretPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool DestroyCaret();
    [DllImport("imm32.dll")] private static extern nint ImmGetContext(nint hwnd);
    [DllImport("imm32.dll")] private static extern bool ImmAssociateContextEx(nint hwnd, nint context, uint flags);
    [DllImport("imm32.dll")] private static extern bool ImmSetOpenStatus(nint context, bool open);
    [DllImport("imm32.dll")] private static extern bool ImmGetConversionStatus(nint context, out uint conversion, out uint sentence);
    [DllImport("imm32.dll")] private static extern bool ImmSetConversionStatus(nint context, uint conversion, uint sentence);
    [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(nint hwnd, nint context);
    [DllImport("imm32.dll")] private static extern bool ImmSetCompositionWindow(nint context, ref CompositionForm form);
    [DllImport("imm32.dll")] private static extern bool ImmSetCandidateWindow(nint context, ref CandidateForm form);
    [DllImport("imm32.dll")] private static extern int ImmGetCompositionStringW(nint context, uint index, [Out] byte[]? buffer, uint length);
}
