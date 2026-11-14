// Minimal device metadata and reversible wallpaper access. No account, network or document inventory.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

public static class VerificationHostProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct MidiCaps
    { public ushort Manufacturer, Product; public uint Version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public ushort Technology, Voices, Notes, ChannelMask; public uint Support; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct WaveCaps
    { public ushort Manufacturer, Product; public uint Version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public uint Formats; public ushort Channels, Reserved; public uint Support; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, ref Rect rectangle, IntPtr data);
    [DllImport("winmm.dll")] private static extern uint midiOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint midiOutGetDevCapsW(UIntPtr id, out MidiCaps caps, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint waveOutGetDevCapsW(UIntPtr id, out WaveCaps caps, uint size);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SystemParametersInfoW(uint action, uint parameter, StringBuilder value, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SystemParametersInfoW(uint action, uint parameter, string value, uint flags);
    public sealed class Device { public int Index; public string Name; public uint Technology; }
    public sealed class Display { public int Width, Height; public uint DpiX, DpiY; }
    public static Device[] Midi()
    {
        var result = new List<Device>();
        for (int i = -1; i < midiOutGetNumDevs(); i++)
            if (midiOutGetDevCapsW(i == -1 ? UIntPtr.MaxValue : new UIntPtr((uint)i), out var caps, (uint)Marshal.SizeOf<MidiCaps>()) == 0)
                result.Add(new Device { Index = i, Name = caps.Name, Technology = caps.Technology });
        return result.ToArray();
    }
    public static Device[] Audio()
    {
        var result = new List<Device>();
        for (int i = -1; i < waveOutGetNumDevs(); i++)
            if (waveOutGetDevCapsW(i == -1 ? UIntPtr.MaxValue : new UIntPtr((uint)i), out var caps, (uint)Marshal.SizeOf<WaveCaps>()) == 0)
                result.Add(new Device { Index = i, Name = caps.Name });
        return result.ToArray();
    }
    public static Display[] Displays()
    {
        var result = new List<Display>(); var old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data) =>
            { GetDpiForMonitor(monitor, 0, out uint x, out uint y); result.Add(new Display { Width = rect.Right - rect.Left, Height = rect.Bottom - rect.Top, DpiX = x, DpiY = y }); return true; }, IntPtr.Zero);
        }
        finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
        return result.ToArray();
    }
    public static string Wallpaper()
    {
        var path = new StringBuilder(32768);
        if (!SystemParametersInfoW(0x73, (uint)path.Capacity, path, 0)) throw new Win32Exception();
        return path.ToString();
    }
    public static void RestoreWallpaper(string path)
    { if (!SystemParametersInfoW(0x14, 0, path, 3)) throw new Win32Exception(); }
}
