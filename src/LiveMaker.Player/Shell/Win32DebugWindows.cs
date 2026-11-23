using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Input;

namespace LiveMaker.Player.Shell;

/// <summary>Independent Unicode system windows, on a dedicated message thread. WM_CLOSE only hides the tool.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class Win32DebugWindows : IDebugWindows
{
    private readonly DebugCommandQueue commands;
    private readonly PlayerLog log;
    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new();
    private readonly string className = "LiveMaker.Debug." + Guid.NewGuid().ToString("N");
    [ThreadStatic] private static Win32DebugWindows? current;
    private Exception? startupError;
    private nint instance, font, console, output, input, send, levelLabel, level;
    private ConsoleLocale Ui => commands.Locale;
    private bool? displayedChinese;
    private Task<DebugReply>? changingLevel;
    private long cursor;
    private LogView? previous;

    public Win32DebugWindows(DebugCommandQueue commands, PlayerLog log)
    {
        this.commands = commands; this.log = log;
        thread = new(Run) { Name = "LiveMaker developer windows", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); ready.Wait();
        if (startupError is not null) { thread.Join(); ready.Dispose(); throw new InvalidOperationException("Developer windows: " + startupError.Message, startupError); }
    }
    public void ToggleConsole() => PostMessageW(console, Toggle, 0, 0);
    public void OpenInspector() => PostMessageW(console, Inspect, 0, 0);
    public void Dispose() { PostMessageW(console, Shutdown, 0, 0); thread.Join(); ready.Dispose(); }

    private void Run()
    {
        nint richEdit = 0; bool registered = false;
        try
        {
            current = this;
            richEdit = NativeLibrary.Load("msftedit.dll", typeof(Win32DebugWindows).Assembly, DllImportSearchPath.System32);
            instance = GetModuleHandleW(null);
            fixed (char* name = className)
            {
                var cls = new WindowClass { Name = name, Procedure = &WindowProc, Instance = instance, Background = 16, Cursor = LoadCursorW(0, 32512) };
                if (RegisterClassW(ref cls) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            registered = true;
            console = Top(Ui[UiText.ConsoleTitle], 920, 480);
            font = CreateFontW(-Scale(16), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
            output = Control(console, 101, "RICHEDIT50W", "", VScroll | 4 | 0x40 | 0x800, border: true); // multiline, autoscroll, read-only
            SendMessageW(output, 0x443, 0, Rgb(23, 29, 40)); // EM_SETBKGNDCOLOR
            SendMessageW(output, 0x435, 0, 4_000_000); // EM_EXLIMITTEXT
            input = Control(console, 102, "EDIT", "", TabStop | 0x80, border: true);
            send = Control(console, 103, "BUTTON", Ui[UiText.Run], TabStop);
            levelLabel = Control(console, 104, "STATIC", Ui[UiText.Level]);
            level = Control(console, 105, "COMBOBOX", "", TabStop | VScroll | 3); // CBS_DROPDOWNLIST
            foreach (var name in Enum.GetNames<LogLevel>()) SendText(level, ComboAdd, 0, name.ToLowerInvariant());
            Layout(console); SetTimer(console, 1, 120, 0);
            ready.Set();
            var shortcut = new Win32ConsoleShortcut();
            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                if (shortcut.Consume(msg.Id, msg.W, msg.L))
                { if (shortcut.TakePress()) ChangeVisibility(); continue; }
                if (msg.Id == KeyDown && msg.W == 13 && (msg.Window == input || msg.Window == value || msg.Window == list))
                {
                    if (Composing(msg.Window) || msg.Window == value && Selected()?.Type == "String" && GetKeyState(0x11) >= 0)
                    { TranslateMessage(ref msg); DispatchMessageW(ref msg); continue; }
                    if (msg.Window == input) Submit(); else if (msg.Window == value) ApplyEdit(); else Expand();
                    continue;
                }
                if (IsDialogMessageW(GetAncestor(msg.Window, 2), ref msg)) continue;
                TranslateMessage(ref msg); DispatchMessageW(ref msg);
            }
        }
        catch (Exception e) { startupError = e; log.Write(LogLevel.Error, LogSource.Player, "Developer UI: " + e.Message); }
        finally
        {
            ready.Set();
            if (editor != 0) DestroyWindow(editor);
            if (console != 0) DestroyWindow(console);
            if (font != 0) DeleteObject(font);
            if (registered) UnregisterClassW(className, instance);
            if (richEdit != 0) NativeLibrary.Free(richEdit);
            current = null;
        }
    }

    private nint Top(string title, int width, int height) => Checked(CreateWindowExW(0, className, title, 0xcf0000, int.MinValue, int.MinValue,
        width, height, 0, 0, instance, 0)); // normal overlapped system window, initially hidden
    private nint Control(nint parent, int id, string cls, string title, uint style = 0, bool border = false)
    {
        var handle = Checked(CreateWindowExW(border ? 0x200u : 0, cls, title, Child | Visible | style, 0, 0, 1, 1, parent, id, instance, 0));
        SendMessageW(handle, SetFont, font, 0); return handle;
    }
    private static nint Checked(nint handle) => handle == 0 ? throw new Win32Exception(Marshal.GetLastWin32Error()) : handle;
    private int Scale(int pixels) => (int)Math.Round(pixels * (GetDpiForWindow(console) / 96.0));
    private static string Text(nint handle)
    {
        int length = GetWindowTextLengthW(handle);
        if (length == 0) return "";
        char[] buffer = new char[length + 1]; fixed (char* p = buffer) return new string(p, 0, GetWindowTextW(handle, p, buffer.Length));
    }
    private static bool Composing(nint hwnd)
    {
        nint context = ImmGetContext(hwnd); if (context == 0) return false;
        try { return ImmGetCompositionStringW(context, 8, 0, 0) > 0; } finally { ImmReleaseContext(hwnd, context); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProc(nint hwnd, uint msg, nuint w, nint l)
    {
        try
        {
            if (current is { } ui && (hwnd == ui.console || hwnd == ui.editor))
            {
                switch (msg)
                {
                    case Toggle: ui.ChangeVisibility(); return 0;
                    case Inspect: ui.ShowEditor(); return 0;
                    case Shutdown: PostQuitMessage(0); return 0;
                    case Close: ShowWindow(hwnd, 0); return 0;
                    case Size: ui.Layout(hwnd); return 0;
                    case Timer: ui.Tick(); return 0;
                    case Command:
                        if (hwnd == ui.editor) ui.EditorCommand(l, (int)(w >> 16));
                        else if (l == ui.send && w >> 16 == 0) ui.Submit();
                        else if (l == ui.level && w >> 16 == 1) ui.SelectLevel(); // CBN_SELCHANGE
                        return 0;
                }
            }
        }
        catch (Exception e) { if (current is { } ui) ui.log.Write(LogLevel.Error, LogSource.Console, ui.Ui.Format(UiText.Failure, e.Message)); }
        return DefWindowProcW(hwnd, msg, w, l);
    }

    private void Layout(nint hwnd)
    {
        GetClientRect(hwnd, out var rect);
        int pad = Scale(8), line = Scale(30), gap = Scale(6), width = Math.Max(1, rect.Right - 2 * pad), height = rect.Bottom;
        if (hwnd == editor) { LayoutEditor(pad, line, gap, width, height); return; }
        int button = Scale(78), combo = Scale(96), labelWidth = Scale(54), bottom = height - pad - line;
        Move(output, pad, pad, width, bottom - gap - pad);
        Move(levelLabel, pad, bottom + Scale(4), labelWidth, line); Move(level, pad + labelWidth, bottom, combo, line * 7);
        int left = labelWidth + combo + gap;
        Move(input, pad + left, bottom, width - left - gap - button, line); Move(send, pad + width - button, bottom, button, line);
    }
    private static void Move(nint hwnd, int x, int y, int w, int h) => MoveWindow(hwnd, x, y, Math.Max(1, w), Math.Max(1, h), true);
    private void ChangeVisibility()
    {
        if (IsWindowVisible(console)) ShowWindow(console, 0);
        else { ShowWindow(console, 5); SetForegroundWindow(console); SetFocus(input); Tick(); }
    }
    private void Submit()
    {
        var command = Text(input);
        if (string.IsNullOrWhiteSpace(command)) return;
        SendMessageW(output, 0x115, 7, 0); // Follow the reply (WM_VSCROLL, SB_BOTTOM).
        var task = commands.Submit(command);
        if (task.IsFaulted) log.Write(LogLevel.Error, LogSource.Console, task.Exception!.GetBaseException().Message);
        SetWindowTextW(input, ""); SetFocus(input);
    }
    private void Tick()
    {
        if (displayedChinese != Ui.Chinese)
        {
            displayedChinese = Ui.Chinese;
            SetWindowTextW(console, Ui[UiText.ConsoleTitle]); SetWindowTextW(send, Ui[UiText.Run]); SetWindowTextW(levelLabel, Ui[UiText.Level]);
            SendText(input, 0x1501, 1, Ui[UiText.EnterCommand]); // EM_SETCUEBANNER
            if (editor != 0) TranslateEditor();
        }
        if (IsWindowVisible(console))
        {
            AppendLog();
            if (changingLevel is not { IsCompleted: false })
            {
                if (changingLevel?.IsFaulted == true) log.Write(LogLevel.Error, LogSource.Console, changingLevel.Exception!.GetBaseException().Message);
                changingLevel = null;
                int minimum = (int)log.View.Minimum;
                if ((int)SendMessageW(level, ComboSelection, 0, 0) != minimum) SendMessageW(level, ComboSelect, minimum, 0);
            }
        }
        if (editor != 0 && IsWindowVisible(editor)) RefreshEditor();
    }
    private void SelectLevel()
    {
        int index = (int)SendMessageW(level, ComboSelection, 0, 0);
        if (Enum.IsDefined((LogLevel)index)) changingLevel = commands.Submit("level " + (LogLevel)index);
    }
    private static int Rgb(int r, int g, int b) => r | g << 8 | b << 16;
    private void AppendLog()
    {
        var lines = log.Read(ref cursor, ref previous, out bool reset);
        if (reset) SetWindowTextW(output, "");
        if (lines.Length == 0) return;
        var scroll = new ScrollInfo { Size = (uint)sizeof(ScrollInfo), Mask = 7 };
        var selection = new Pair(); var position = new Pair();
        SendMessageW(output, 0x434, 0, (nint)(&selection)); // EM_EXGETSEL
        bool follow = reset || selection.A == selection.B && (!GetScrollInfo(output, 1, ref scroll) || scroll.Position + scroll.Page + 1 >= scroll.Max);
        if (!follow) SendMessageW(output, 0x4dd, 0, (nint)(&position)); // EM_GETSCROLLPOS
        SendMessageW(output, SetRedraw, 0, 0);
        if (GetWindowTextLengthW(output) > 180_000)
        {
            SendMessageW(output, EditSel, 0, 60_000); SendText(output, ReplaceSel, 0, "");
            selection.A = Math.Max(0, selection.A - 60_000); selection.B = Math.Max(0, selection.B - 60_000);
        }
        SendMessageW(output, EditSel, int.MaxValue, int.MaxValue);
        // Batch consecutive lines of the same colour, especially with instruction tracing enabled.
        for (int i = 0; i < lines.Length;)
        {
            var level = lines[i].Level; var text = new StringBuilder();
            do { text.Append(lines[i++]).Append('\r'); } while (i < lines.Length && lines[i].Level == level);
            int color = level switch { LogLevel.Error => Rgb(255, 133, 128), LogLevel.Warn => Rgb(255, 210, 110),
                LogLevel.Info => Rgb(223, 233, 240), LogLevel.Debug => Rgb(119, 214, 240), _ => Rgb(176, 174, 197) };
            var format = new CharFormat { Size = (uint)sizeof(CharFormat), Mask = 0x40000000, Color = (uint)color };
            SendMessageW(output, 0x444, 1, (nint)(&format)); // EM_SETCHARFORMAT, SCF_SELECTION
            SendText(output, ReplaceSel, 0, text.ToString());
        }
        SendMessageW(output, SetRedraw, 1, 0);
        if (follow) SendMessageW(output, 0x115, 7, 0);
        else
        {
            SendMessageW(output, 0x437, 0, (nint)(&selection)); // EM_EXSETSEL
            SendMessageW(output, 0x4de, 0, (nint)(&position)); // EM_SETSCROLLPOS
        }
        InvalidateRect(output, 0, false);
    }
}
