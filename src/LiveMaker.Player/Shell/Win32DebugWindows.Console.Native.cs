using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private const uint ConsoleWake = 0x8020, ConsoleHintWake = 0x8021, ConsoleShowOffscreen = 0x8022;
    private const uint CNoZOrder = 4, CNoActivate = 16, CNoMove = 2;
    private const uint CByPosition = 0x400, CPopup = 0x10, CSeparator = 0x800, CChecked = 8, CDisabled = 1;
    private const uint CExGetSel = 0x434, CExSetSel = 0x437, CGetScroll = 0x4dd, CSetScroll = 0x4de;
    private const nuint CFindTimer = 10, CStatusTimer = 11;
    [StructLayout(LayoutKind.Sequential)] private struct CMinMax { public Pair Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack; }
    [StructLayout(LayoutKind.Sequential)] private struct CAccel { public byte Flags; public ushort Key, Id; }
    [StructLayout(LayoutKind.Sequential)] private struct CControls { public int Size, Classes; }
    [StructLayout(LayoutKind.Sequential)] private struct CParaFormat2
    {
        public uint Size, Mask;
        public ushort Numbering, Effects;
        public int StartIndent, RightIndent, Offset;
        public ushort Alignment; public short TabCount; public fixed int Tabs[32];
        public int SpaceBefore, SpaceAfter, LineSpacing;
        public short Style; public byte LineSpacingRule, OutlineLevel;
        public ushort ShadingWeight, ShadingStyle, NumberingStart, NumberingStyle, NumberingTab, BorderSpace, BorderWidth, Borders;
    }

    [DllImport("comctl32")] private static extern bool InitCommonControlsEx(ref CControls controls);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] private static extern bool KillTimer(nint hwnd, nuint id);
    [DllImport("user32")] private static extern nint CreateMenu();
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32")] private static extern bool DeleteMenu(nint menu, uint id, uint flags);
    [DllImport("user32")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32")] private static extern bool SetMenu(nint hwnd, nint menu);
    [DllImport("user32")] private static extern bool DrawMenuBar(nint hwnd);
    [DllImport("user32")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32")] private static extern nint GetSubMenu(nint menu, int pos);
    [DllImport("user32")] private static extern bool CheckMenuRadioItem(nint menu, uint first, uint last, uint item, uint flags);
    [DllImport("user32")] private static extern uint CheckMenuItem(nint menu, uint id, uint flags);
    [DllImport("user32")] private static extern uint EnableMenuItem(nint menu, uint id, uint flags);
    [DllImport("user32")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint parameters);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref Pair pt);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint hwnd, string text, string caption, uint flags);
    [DllImport("user32")] private static extern nint CreateAcceleratorTableW(CAccel* bindings, int count);
    [DllImport("user32")] private static extern bool DestroyAcceleratorTable(nint table);
    [DllImport("user32")] private static extern int TranslateAcceleratorW(nint hwnd, nint table, ref Message msg);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int color);
    [DllImport("user32")] private static extern int GetSysColor(int color);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern int SetTextColor(nint dc, int color);
    [DllImport("gdi32")] private static extern int SetBkColor(nint dc, int color);
    [DllImport("gdi32")] private static extern int GetTextFaceW(nint dc, int count, char* face);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Pair size);
}

/// <summary>GDI+ exposes the installed family name for a LANGID independent of the Windows display language.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe class Win32ConsoleFontNames
{
    public static string[] EnglishFamilies()
    {
        var startup = new Startup { Version = 1 };
        if (GdiplusStartup(out var token, ref startup, 0) != 0) return [];
        try
        {
            if (GdipNewInstalledFontCollection(out var collection) != 0 || GdipGetFontCollectionFamilyCount(collection, out int count) != 0 || count < 1) return [];
            var families = new nint[count]; char* name = stackalloc char[32];
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            fixed (nint* p = families)
            {
                if (GdipGetFontCollectionFamilyList(collection, count, p, out int found) != 0) return [];
                for (int i = 0; i < found; i++)
                    if (GdipGetFamilyName(p[i], name, 0x409) == 0 && *name is not ('\0' or '@')) names.Add(new string(name));
            }
            return [.. names]; // The family list borrows handles from the installed collection.
        }
        finally { GdiplusShutdown(token); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Startup { public uint Version; public nint Callback; public int NoThread, NoCodecs; }
    [DllImport("gdiplus")] private static extern int GdiplusStartup(out nuint token, ref Startup startup, nint output);
    [DllImport("gdiplus")] private static extern void GdiplusShutdown(nuint token);
    [DllImport("gdiplus")] private static extern int GdipNewInstalledFontCollection(out nint collection);
    [DllImport("gdiplus")] private static extern int GdipGetFontCollectionFamilyCount(nint collection, out int count);
    [DllImport("gdiplus")] private static extern int GdipGetFontCollectionFamilyList(nint collection, int count, nint* families, out int found);
    [DllImport("gdiplus")] private static extern int GdipGetFamilyName(nint family, char* name, ushort language);
}
