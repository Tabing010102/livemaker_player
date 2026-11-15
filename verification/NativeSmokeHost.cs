// Process-scoped Win32 helpers. Used by the coordinator's runner and synthetic stand-in tests only.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

public sealed class NativeSmokeJob : SafeHandleZeroOrMinusOneIsInvalid
{
    [StructLayout(LayoutKind.Sequential)] private struct Limits
    {
        public long ProcessTime, JobTime; public uint Flags; public UIntPtr MinWorking, MaxWorking;
        public uint ActiveProcesses; public UIntPtr Affinity; public uint Priority, Scheduling;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct Startup
    {
        public int Size; public string Reserved, Desktop, Title; public uint X, Y, Width, Height, XChars, YChars, Fill, Flags;
        public ushort Show, ReservedSize; public IntPtr ReservedBytes, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr Process, Thread; public uint Id, ThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int type, ref Limits limits, int length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcess(string app, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string directory, ref Startup startup, out ProcessInfo process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr value);
    public NativeSmokeJob() : base(true)
    {
        SetHandle(CreateJobObject(IntPtr.Zero, null));
        if (IsInvalid) throw new Win32Exception();
        var limits = new Limits { Flags = 0x2000 }; // KILL_ON_JOB_CLOSE, including abrupt runner termination.
        if (!SetInformationJobObject(handle, 9, ref limits, Marshal.SizeOf<Limits>())) { Dispose(); throw new Win32Exception(); }
    }
    public Process Launch(string executable, string arguments, string directory)
    {
        var startup = new Startup { Size = Marshal.SizeOf<Startup>() };
        if (!CreateProcess(executable, new StringBuilder("\"" + executable + "\" " + arguments), IntPtr.Zero, IntPtr.Zero, false, 4, IntPtr.Zero, directory, ref startup, out ProcessInfo info)) throw new Win32Exception();
        try
        {
            if (!AssignProcessToJobObject(handle, info.Process)) throw new Win32Exception();
            var process = Process.GetProcessById((int)info.Id); var retained = process.Handle;
            if (ResumeThread(info.Thread) == uint.MaxValue) { process.Dispose(); throw new Win32Exception(); }
            return process;
        }
        catch { TerminateProcess(info.Process, 1); throw; }
        finally { CloseHandle(info.Thread); CloseHandle(info.Process); }
    }
    protected override bool ReleaseHandle() { return CloseHandle(handle); }
}

public static class NativeSmokeHost
{
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr value, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr value);
    public static bool Exited(long handle) { return handle != 0 && WaitForSingleObject(new IntPtr(handle), 0) == 0; }
    public static int ExitCode(long handle) { if (!GetExitCodeProcess(new IntPtr(handle), out uint code)) throw new Win32Exception(); return unchecked((int)code); }
    public static void Release(long handle) { if (handle != 0) CloseHandle(new IntPtr(handle)); }
    private delegate bool EnumProc(IntPtr window, IntPtr parameter);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr value);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr value);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint id);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    public sealed class Button { public long Handle; public int Id; public string Text; }
    public sealed class Dialog { public long Handle; public string Class, Title, Text; public Button[] Buttons; }
    private static string Text(IntPtr window, bool type = false)
    {
        var text = new StringBuilder(8192);
        if (type) GetClassName(window, text, text.Capacity); else GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }
    public static Dialog[] Dialogs(int processId)
    {
        var result = new List<Dialog>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint id);
            if (id != (uint)processId || !IsWindowVisible(window)) return true;
            string type = Text(window, true);
            if (type != "#32770" && type != "TMessageForm" && type != "TFormError") return true;
            var texts = new List<string>(); var buttons = new List<Button>();
            EnumChildWindows(window, (child, parameter) =>
            {
                string text = Text(child); if (text.Length > 0) texts.Add(text);
                string cls = Text(child, true);
                if (cls.Equals("Button", StringComparison.OrdinalIgnoreCase) || cls == "TButton" || cls == "TBitBtn")
                    buttons.Add(new Button { Handle = child.ToInt64(), Id = GetDlgCtrlID(child), Text = text });
                return true;
            }, IntPtr.Zero);
            result.Add(new Dialog { Handle = window.ToInt64(), Class = type, Title = Text(window), Text = string.Join("\n", texts), Buttons = buttons.ToArray() });
            return true;
        }, IntPtr.Zero);
        return result.ToArray();
    }
    public static void Close(IntPtr window) { PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero); }
    public static void Press(long button) { PostMessage(new IntPtr(button), 0xF5, IntPtr.Zero, IntPtr.Zero); }
    public static void Mouse(IntPtr window, int x, int y, bool down)
    {
        if (!GetClientRect(window, out Rect r)) return;
        x = x * r.Right / 640; y = y * r.Bottom / 480;
        var location = new IntPtr((y << 16) | (x & 0xffff));
        PostMessage(window, 0x200, IntPtr.Zero, location);
        PostMessage(window, down ? 0x201U : 0x202U, down ? new IntPtr(1) : IntPtr.Zero, location);
    }
    // A conservative blank-title detector, not pixel-parity acceptance. The coordinator reviews the PNGs.
    public static int NonWhiteSamples(IntPtr window)
    {
        if (!GetClientRect(window, out Rect r)) return 0;
        IntPtr dc = GetDC(window); if (dc == IntPtr.Zero) return 0;
        try
        {
            int count = 0;
            for (int y = 40; y < 450; y += 5) for (int x = 30; x < 610; x += 5)
            {
                uint p = GetPixel(dc, x * r.Right / 640, y * r.Bottom / 480);
                if (p != uint.MaxValue && ((p & 255) < 230 || ((p >> 8) & 255) < 230 || ((p >> 16) & 255) < 230)) count++;
            }
            return count;
        }
        finally { ReleaseDC(window, dc); }
    }
    public static Process[] ProcessesUnder(string directory)
    {
        string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var found = new List<Process>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.MainModule.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { var handle = process.Handle; found.Add(process); continue; }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException) { }
            process.Dispose();
        }
        return found.ToArray();
    }
}
