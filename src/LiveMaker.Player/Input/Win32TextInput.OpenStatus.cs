using System.Runtime.InteropServices;

namespace LiveMaker.Player.Input;

public sealed partial class Win32TextInput
{
    private readonly Dictionary<string, bool> requestedOpen = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, bool> CaptureModes()
    {
        var result = new Dictionary<string, bool>(requestedOpen, StringComparer.OrdinalIgnoreCase);
        if (inputMode?.Name is { } name) result[name] = GetOpened(name);
        return result;
    }
    internal void RestoreModes(Dictionary<string, bool> modes)
    {
        inputMode = null; committed.Clear(); Composition = ""; CompositionCursor = 0; Composing = false;
        requestedOpen.Clear(); foreach (var (name, opened) in modes) requestedOpen[name] = opened;
    }
    public bool GetOpened(string name)
    {
        if (!string.Equals(inputMode?.Name, name, StringComparison.OrdinalIgnoreCase)) return requestedOpen.GetValueOrDefault(name);
        var context = ImmGetContext(window);
        if (context == 0) return false;
        try { return ImmGetOpenStatus(context); }
        finally { ImmReleaseContext(window, context); }
    }
    public bool SetOpened(string name, bool opened)
    {
        requestedOpen[name] = opened;
        if (!string.Equals(inputMode?.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
        var context = ImmGetContext(window);
        if (context == 0) return false;
        try { return ImmSetOpenStatus(context, opened); }
        finally { ImmReleaseContext(window, context); }
    }
    [DllImport("imm32.dll")] private static extern bool ImmGetOpenStatus(nint context);
}
