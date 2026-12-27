using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LiveMaker.Core.Host;
using Microsoft.Win32;

namespace LiveMaker.Player;

[SupportedOSPlatform("windows")]
internal static class NativeSystemDialogs
{
    internal static bool Message(nint owner, string text) => Message(owner, text, "LiveMaker Player");
    internal static bool Message(nint owner, string text, string title) => MessageBoxW(owner, text, title, 0x30) == 1;
    internal static void ScriptError(nint owner, string text) => MessageBoxW(owner, text, "LiveMaker Player — 脚本错误 / Script error", 0x10);
    internal static bool ConfirmOverwrite(nint owner, string path) => MessageBoxW(owner, "Overwrite " + path + "?", "LiveMaker Player", 0x24) == 6;
    internal static string? Select(nint owner, PathDialogKind kind, string initial, string filter, string directory)
    {
        // The native common dialogs run on the window thread and pump its messages.
        if (kind == PathDialogKind.Directory)
        {
            int hr = OleInitialize(0);
            try
            {
                var display = Marshal.AllocHGlobal(520);
                try
                {
                    var browse = new BrowseInfo { Owner = owner, DisplayName = display, Title = "Select directory", Flags = hr >= 0 ? 0x51u : 1u };
                    var pidl = SHBrowseForFolderW(ref browse);
                    if (pidl == 0) return null;
                    try { var path = new StringBuilder(32768); return SHGetPathFromIDListEx(pidl, path, (uint)path.Capacity, 0) ? path.ToString() : null; }
                    finally { Marshal.FreeCoTaskMem(pidl); }
                }
                finally { Marshal.FreeHGlobal(display); }
            }
            finally { if (hr >= 0) OleUninitialize(); }
        }
        var buffer = Marshal.AllocHGlobal(65536);
        var mask = Marshal.StringToHGlobalUni((filter.Length == 0 || filter.Split('|').Length % 2 != 0 ? "All files|*.*" : filter).Replace('|', '\0') + "\0\0");
        var cwd = Environment.CurrentDirectory;
        try
        {
            var chars = (initial.Length < 32767 ? initial : "").ToCharArray();
            Marshal.Copy(chars, 0, buffer, chars.Length); Marshal.WriteInt16(buffer, chars.Length * 2, 0);
            var data = new OpenFileName
            {
                Size = Marshal.SizeOf<OpenFileName>(), Owner = owner, Filter = mask, FilterIndex = 1,
                File = buffer, MaxFile = 32768, InitialDirectory = directory,
                Flags = 0x0208080cu | (kind == PathDialogKind.OpenFile ? 0x1000u : 0x10002u)
            };
            return (kind == PathDialogKind.OpenFile ? GetOpenFileNameW(ref data) : GetSaveFileNameW(ref data)) ? Marshal.PtrToStringUni(buffer) : null;
        }
        finally { Environment.CurrentDirectory = cwd; Marshal.FreeHGlobal(buffer); Marshal.FreeHGlobal(mask); }
    }

    internal static bool SetWallpaper(string path, int placement)
    {
        using var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true);
        if (desktop is null) return false;
        desktop.SetValue("WallpaperStyle", placement == 2 ? "2" : "0"); desktop.SetValue("TileWallpaper", placement == 1 ? "1" : "0");
        return SystemParametersInfoW(20, 0, path, 3);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int Size; public nint Owner, Instance, Filter, CustomFilter;
        public uint MaxCustomFilter, FilterIndex; public nint File; public uint MaxFile;
        public nint FileTitle; public uint MaxFileTitle; public string? InitialDirectory, Title;
        public uint Flags; public ushort FileOffset, FileExtension; public nint DefaultExtension, CustomData, Hook, TemplateName, Reserved;
        public uint ReservedValue, FlagsEx;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BrowseInfo
    {
        public nint Owner, Root, DisplayName; public string? Title; public uint Flags;
        public nint Callback, Parameter; public int Image;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] private static extern bool GetOpenFileNameW(ref OpenFileName data);
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] private static extern bool GetSaveFileNameW(ref OpenFileName data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint SHBrowseForFolderW(ref BrowseInfo data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool SHGetPathFromIDListEx(nint pidl, StringBuilder path, uint count, uint flags);
    [DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfoW(uint action, uint parameter, string value, uint flags);
}
