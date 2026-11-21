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
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref DialogPoint point);
    [StructLayout(LayoutKind.Sequential)] private struct DialogPoint { public int X, Y; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window, uint msg, UIntPtr count, StringBuilder text, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    public sealed class Button { public long Handle; public int Id; public string Text; }
    public sealed class Dialog { public long Handle; public string Class, Title, Text; public string[] StaticTexts; public Button[] Buttons; public int BodyTop, BodyBottom; }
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
            GetWindowRect(window, out Rect bounds); var origin = new DialogPoint(); ClientToScreen(window, ref origin);
            int bottom = bounds.Bottom - bounds.Top;
            EnumChildWindows(window, (child, parameter) =>
            {
                if (!IsWindowVisible(child)) return true;
                string text = Text(child);
                string cls = Text(child, true);
                if (cls.Equals("Button", StringComparison.OrdinalIgnoreCase) || cls == "TButton" || cls == "TBitBtn")
                {
                    buttons.Add(new Button { Handle = child.ToInt64(), Id = GetDlgCtrlID(child), Text = text });
                    if (GetWindowRect(child, out Rect rect)) bottom = Math.Min(bottom, rect.Top - bounds.Top);
                }
                else if (cls.Equals("Static", StringComparison.OrdinalIgnoreCase) || cls == "TStaticText" || cls == "TLabel")
                {
                    var value = new StringBuilder(8192);
                    if (SendMessageTimeout(child, 0x000D, (UIntPtr)value.Capacity, value, 2, 150, out UIntPtr length) != IntPtr.Zero && length != UIntPtr.Zero) text = value.ToString();
                    if (text.Length > 0) texts.Add(text);
                }
                return true;
            }, IntPtr.Zero);
            result.Add(new Dialog { Handle = window.ToInt64(), Class = type, Title = Text(window), Text = string.Join("\n", texts),
                StaticTexts = texts.ToArray(), Buttons = buttons.ToArray(), BodyTop = origin.Y - bounds.Top, BodyBottom = bottom });
            return true;
        }, IntPtr.Zero);
        return result.ToArray();
    }
    public static void Close(IntPtr window) { PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero); }
    public static void Press(long button) { PostMessage(new IntPtr(button), 0xF5, IntPtr.Zero, IntPtr.Zero); }
    // A conservative blank-title detector, not pixel-parity acceptance. The coordinator reviews the PNGs.
    // GetPixel on another process's window DC returned no usable colors on the coordinator machine; sample BitBlt pixels instead.
    public static int NonWhiteSamples(IntPtr window)
    {
        byte[] pixels; int width, height;
        try { pixels = NativeCapture.ClientPixels(window, out width, out height); }
        catch (IOException) { return 0; }
        int count = 0;
        for (int y = 40; y < 450; y += 5) for (int x = 30; x < 610; x += 5)
        {
            int p = ((y * height / 480) * width + x * width / 640) * 4;
            if (pixels[p] < 230 || pixels[p + 1] < 230 || pixels[p + 2] < 230) count++;
        }
        return count;
    }
    public static Process[] ProcessesUnder(string directory)
    {
        string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var found = new List<Process>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                // A process can exit between enumeration and its module query (MainModule can be null).
                string image = process.MainModule?.FileName;
                if (image != null && image.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { var handle = process.Handle; found.Add(process); continue; }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException) { }
            process.Dispose();
        }
        return found.ToArray();
    }
}

// Device input is used only by the coordinator. Stand-in tests simulate the state machine;
// they do not move the desktop cursor or inject keyboard/mouse events.
public sealed class NativeSmokeInput : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] private struct InputData { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Window; public uint Id; public UIntPtr W; public IntPtr L; public uint Time; public Point Point; public uint Private; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    private delegate bool ChildProc(IntPtr child, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr window, ChildProc callback, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int show);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Message message, IntPtr window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref Message message);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int count);
    private readonly bool simulated, saved;
    private Point original;
    private IntPtr focusWindow;
    private bool down;
    private bool controlDown;
    public void ControlDown() { if (!simulated) Send(new Input { Type = 1, Data = new InputData { Key = new KeyInput { Key = 0x11 } } }); controlDown = true; }
    public void ControlUp() { if (controlDown && !simulated) Send(new Input { Type = 1, Data = new InputData { Key = new KeyInput { Key = 0x11, Flags = 2 } } }); controlDown = false; }
    public static int InputSize { get { return Marshal.SizeOf<Input>(); } }
    public NativeSmokeInput(bool simulate)
    {
        simulated = simulate;
        if (InputSize != (IntPtr.Size == 8 ? 40 : 28)) throw new InvalidOperationException("Incorrect INPUT ABI");
        if (!simulated)
        {
            IntPtr old = SetThreadDpiAwarenessContext(new IntPtr(-4));
            try { saved = GetCursorPos(out original); if (!saved) throw new Win32Exception("Could not save cursor position"); }
            finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
        }
    }
    private static void Send(Input input)
    { if (SendInput(1, new[] { input }, InputSize) != 1) throw new Win32Exception(Marshal.GetLastWin32Error(), "SendInput failed"); }
    public void Focus(IntPtr window)
    {
        if (simulated) return;
        ShowWindowAsync(window, 9);
        SetForegroundWindow(window);
        if (GetForegroundWindow() == window) return;
        uint current = GetCurrentThreadId(), foreground = GetWindowThreadProcessId(GetForegroundWindow(), out _), target = GetWindowThreadProcessId(window, out _);
        bool a = false, b = false;
        try
        {
            if (foreground != 0 && foreground != current) a = AttachThreadInput(current, foreground, true);
            if (target != current && target != foreground) b = AttachThreadInput(current, target, true);
            BringWindowToTop(window); SetForegroundWindow(window);
        }
        finally { if (b) AttachThreadInput(current, target, false); if (a) AttachThreadInput(current, foreground, false); }
        if (GetForegroundWindow() != window)
        {
            Send(new Input { Type = 1, Data = new InputData { Key = new KeyInput { Key = 0x12 } } });
            Send(new Input { Type = 1, Data = new InputData { Key = new KeyInput { Key = 0x12, Flags = 2 } } });
            SetForegroundWindow(window);
        }
        IntPtr holder = GetForegroundWindow();
        if (holder != window) throw new InvalidOperationException("Could not foreground the target window; foreground is " + Describe(holder));
    }
    // Names the window that would receive input instead of the game (another program's popup, for example).
    private static string Describe(IntPtr window)
    {
        if (window == IntPtr.Zero) return "<none>";
        var title = new StringBuilder(256); GetWindowText(window, title, title.Capacity);
        var cls = new StringBuilder(256); GetClassName(window, cls, cls.Capacity);
        GetWindowThreadProcessId(window, out uint pid);
        string name = "?";
        try { using (var p = Process.GetProcessById((int)pid)) name = p.ProcessName; } catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) { }
        return "'" + title + "' [" + cls + "] " + name + "#" + pid;
    }
    // A click is only sent when the window under the cursor belongs to the game process.
    private static void RequireUnobstructed(IntPtr window)
    {
        IntPtr old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            if (!GetCursorPos(out Point point)) throw new Win32Exception("Could not read cursor position");
            IntPtr hit = WindowFromPoint(point);
            GetWindowThreadProcessId(window, out uint game);
            GetWindowThreadProcessId(hit, out uint owner);
            if (hit == IntPtr.Zero || owner != game)
                throw new InvalidOperationException("Click point (" + point.X + "," + point.Y + ") is covered by " + Describe(hit));
        }
        finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
    }
    public sealed class Target
    {
        public int X, Y, LogicalX, LogicalY, LogicalWidth, LogicalHeight, PanelX, PanelY, PanelWidth, PanelHeight, FrameX, FrameY;
    }
    // The Delphi form's *client* includes its toolbar. Coordinates in the manifest are pixels of the LPB canvas.
    public static Target ProjectPoint(int px, int py, int width, int height, int logicalWidth, int logicalHeight, int x, int y)
    {
        if (width <= 0 || height <= 0 || logicalWidth <= 0 || logicalHeight <= 0 || (uint)x >= logicalWidth || (uint)y >= logicalHeight)
            throw new ArgumentOutOfRangeException("Invalid game canvas or point");
        double scale = Math.Min(width / (double)logicalWidth, height / (double)logicalHeight);
        return new Target { LogicalX=x, LogicalY=y, LogicalWidth=logicalWidth, LogicalHeight=logicalHeight,
            PanelX=px, PanelY=py, PanelWidth=width, PanelHeight=height,
            X=px+(int)Math.Floor((width-logicalWidth*scale)/2+(x+0.5)*scale), Y=py+(int)Math.Floor((height-logicalHeight*scale)/2+(y+0.5)*scale) };
    }
    public Target Move(IntPtr window, int x, int y, int logicalWidth, int logicalHeight, bool native)
    {
        Focus(window);
        if (simulated) return ProjectPoint(0, 0, logicalWidth, logicalHeight, logicalWidth, logicalHeight, x, y);
        IntPtr old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            IntPtr panel = window;
            if (native)
            {
                panel = IntPtr.Zero; long largest = 0;
                EnumChildWindows(window, (child, data) => {
                    if (!IsWindowVisible(child) || !GetClientRect(child, out Rect client)) return true;
                    var cls = new StringBuilder(128); GetClassName(child, cls, cls.Capacity);
                    long area = (long)client.Right * client.Bottom;
                    if (cls.ToString() == "TBasePanel" && area > largest) { panel = child; largest = area; }
                    return true;
                }, IntPtr.Zero);
                if (panel == IntPtr.Zero) throw new InvalidOperationException("No visible TBasePanel for native canvas input");
            }
            var origin = new Point();
            if (!GetClientRect(panel, out Rect r) || !ClientToScreen(panel, ref origin)) throw new Win32Exception();
            var target = ProjectPoint(origin.X, origin.Y, r.Right, r.Bottom, logicalWidth, logicalHeight, x, y);
            if (GetWindowRect(window, out Rect frame)) { target.FrameX = target.X - frame.Left; target.FrameY = target.Y - frame.Top; }
            if (!SetCursorPos(target.X, target.Y)) throw new Win32Exception();
            return target;
        }
        finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
    }
    public void Down(IntPtr window)
    {
        if (!simulated)
        {
            IntPtr holder = GetForegroundWindow();
            if (holder != window) throw new InvalidOperationException("Target lost foreground before click; foreground is " + Describe(holder));
            RequireUnobstructed(window);
            Send(new Input { Data = new InputData { Mouse = new MouseInput { Flags = 2 } } });
        }
        down = true;
    }
    public void Up()
    {
        if (down && !simulated) Send(new Input { Data = new InputData { Mouse = new MouseInput { Flags = 4 } } });
        down = false;
    }
    public void Away()
    {
        if (simulated) return;
        focusWindow = CreateWindowEx(0, "STATIC", "Native smoke: 5 second focus reference", 0x10CF0000, 40, 40, 360, 100, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (focusWindow == IntPtr.Zero) throw new Win32Exception();
        Focus(focusWindow);
    }
    public void Back(IntPtr window)
    {
        if (focusWindow != IntPtr.Zero) { DestroyWindow(focusWindow); focusWindow = IntPtr.Zero; }
        Focus(window);
    }
    public void Pump()
    { if (focusWindow != IntPtr.Zero) while (PeekMessage(out Message message, focusWindow, 0, 0, 1)) { TranslateMessage(ref message); DispatchMessage(ref message); } }
    public void Dispose()
    {
        ControlUp();
        try { Up(); }
        finally
        {
            if (focusWindow != IntPtr.Zero) { DestroyWindow(focusWindow); focusWindow = IntPtr.Zero; }
            if (saved)
            {
                IntPtr old = SetThreadDpiAwarenessContext(new IntPtr(-4));
                try { if (!SetCursorPos(original.X, original.Y)) throw new Win32Exception("Could not restore cursor position"); }
                finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
            }
        }
    }
}
