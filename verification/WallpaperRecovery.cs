// Persist the wallpaper configuration locally before the test, including distinct monitor images and slideshows.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;

public static class VerificationWallpaper
{
    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")] private class DesktopClass { }
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktop
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] out string path);
        void GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitor);
        void GetMonitorDevicePathCount(out uint count);
        void GetMonitorRect([MarshalAs(UnmanagedType.LPWStr)] string monitor, IntPtr rectangle);
        void SetBackgroundColor(uint color);
        void GetBackgroundColor(out uint color);
        void SetPosition(int position);
        void GetPosition(out int position);
        void SetSlideshow(IShellArray items);
        void GetSlideshow(out IShellArray items);
        void SetSlideshowOptions(uint options, uint interval);
        void GetSlideshowOptions(out uint options, out uint interval);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string monitor, int direction);
        void GetStatus(out uint status);
        void Enable([MarshalAs(UnmanagedType.Bool)] bool enabled);
    }
    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellArray
    {
        void BindToHandler(IntPtr bind, ref Guid handler, ref Guid id, out IntPtr value);
        void GetPropertyStore(int flags, ref Guid id, out IntPtr value);
        void GetPropertyDescriptionList(IntPtr key, ref Guid id, out IntPtr value);
        void GetAttributes(int flags, uint mask, out uint attributes);
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
    }
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bind, ref Guid handler, ref Guid id, out IntPtr value);
        void GetParent(out IntPtr parent);
        void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHParseDisplayName(string name, IntPtr context, out IntPtr pidl, uint flags, out uint attributes);
    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SHCreateShellItemArrayFromIDLists(uint count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] pidls, out IShellArray items);
    public sealed class Monitor { public string Id { get; set; } public string Path { get; set; } }
    public sealed class State
    {
        public List<Monitor> Monitors { get; set; } = new List<Monitor>();
        public List<string> Slideshow { get; set; } = new List<string>();
        public uint Color { get; set; } public int Position { get; set; } public uint Status { get; set; }
        public uint SlideshowOptions { get; set; } public uint SlideshowInterval { get; set; }
    }
    public static string CaptureJson()
    {
        var desktop = (IDesktop)new DesktopClass();
        try
        {
            var state = new State(); desktop.GetMonitorDevicePathCount(out uint count);
            for (uint i = 0; i < count; i++) { desktop.GetMonitorDevicePathAt(i, out string id); desktop.GetWallpaper(id, out string path); state.Monitors.Add(new Monitor { Id = id, Path = path }); }
            desktop.GetPosition(out int position); state.Position = position;
            desktop.GetBackgroundColor(out uint color); state.Color = color;
            desktop.GetStatus(out uint status); state.Status = status;
            if ((status & 2) != 0)
            {
                desktop.GetSlideshowOptions(out uint options, out uint interval); state.SlideshowOptions = options; state.SlideshowInterval = interval;
                desktop.GetSlideshow(out IShellArray items);
                try
                {
                    items.GetCount(out uint itemCount);
                    for (uint i = 0; i < itemCount; i++) { items.GetItemAt(i, out IShellItem item); try { item.GetDisplayName(0x80028000, out string name); state.Slideshow.Add(name); } finally { Marshal.ReleaseComObject(item); } }
                }
                finally { Marshal.ReleaseComObject(items); }
            }
            return JsonSerializer.Serialize(state);
        }
        finally { Marshal.ReleaseComObject(desktop); }
    }
    public static void RestoreJson(string json)
    {
        var state = JsonSerializer.Deserialize<State>(json) ?? throw new ArgumentException("Missing wallpaper state.");
        var desktop = (IDesktop)new DesktopClass();
        try
        {
            desktop.SetBackgroundColor(state.Color); desktop.SetPosition(state.Position);
            foreach (var monitor in state.Monitors) desktop.SetWallpaper(monitor.Id, monitor.Path);
            if (state.Slideshow.Count != 0)
            {
                var pidls = new IntPtr[state.Slideshow.Count]; IShellArray items = null;
                try
                {
                    for (int i = 0; i < pidls.Length; i++) SHParseDisplayName(state.Slideshow[i], IntPtr.Zero, out pidls[i], 0, out uint attributes);
                    SHCreateShellItemArrayFromIDLists((uint)pidls.Length, pidls, out items);
                    desktop.SetSlideshow(items); desktop.SetSlideshowOptions(state.SlideshowOptions, state.SlideshowInterval);
                }
                finally { if (items != null) Marshal.ReleaseComObject(items); foreach (var pidl in pidls) if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl); }
            }
            desktop.Enable((state.Status & 1) != 0);
        }
        finally { Marshal.ReleaseComObject(desktop); }
    }
}
