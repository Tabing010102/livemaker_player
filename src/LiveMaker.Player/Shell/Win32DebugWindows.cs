using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Input;
using LiveMaker.Player.Control;

namespace LiveMaker.Player.Shell;

/// <summary>
/// Independent Unicode system windows, on a dedicated message thread. WM_CLOSE only hides the tool.
/// This file owns the thread, the window class, the message loop and the shared messages; each tool
/// handles its own messages in <c>ConsoleMessage</c> (console) and <c>EditorMessage</c> (variable inspector).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class Win32DebugWindows : IDebugWindows
{
    private readonly DebugCommandQueue commands;
    private readonly PlayerLog log;
    private readonly DialogSlot dialogs;
    private nint modalReceiver;
    private volatile bool shuttingDown;
    public bool ConsoleVisible => IsWindowVisible(console);
    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new();
    private readonly string className = "LiveMaker.Debug." + Guid.NewGuid().ToString("N");
    [ThreadStatic] private static Win32DebugWindows? current;
    private Exception? startupError;
    private nint instance, font;
    private ConsoleLocale Ui => commands.Locale;
    private bool? displayedChinese;
    private long consoleThemeVersion, editorThemeVersion, batchThemeVersion;

    public Win32DebugWindows(DebugCommandQueue commands, PlayerLog log, DialogSlot? dialogs = null)
    {
        this.commands = commands; this.log = log; this.dialogs = dialogs ?? new();
        thread = new(Run) { Name = "LiveMaker developer windows", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); ready.Wait();
        if (startupError is not null) { thread.Join(); ready.Dispose(); throw new InvalidOperationException("Developer windows: " + startupError.Message, startupError); }
    }
    public void ToggleConsole() => PostMessageW(console, Toggle, 0, 0);
    public void OpenInspector() => PostMessageW(console, Inspect, 0, 0);
    private CacheDialog? cacheDialog;
    public void OpenCache(CacheDialogSnapshot snapshot) => OpenCache(snapshot, activate: true);
    internal void OpenCache(CacheDialogSnapshot snapshot, bool activate) => (cacheDialog ??= new(commands, log, console, activate)).Show(snapshot);
    internal nint CacheHandle => cacheDialog?.Handle ?? 0;
    private SnapshotDialog? snapshotDialog;
    public Task OpenSnapshots(string directory, string reply) => OpenSnapshots(directory, reply, activate: true);
    internal Task OpenSnapshots(string directory, string reply, bool activate) => (snapshotDialog ??= new(commands, log, console, activate, directory)).Show(reply);
    internal nint SnapshotHandle => snapshotDialog?.Handle ?? 0;
    private SaveLocationDialog? saveLocationDialog;
    public void OpenSaveLocation(SaveLocationUiSnapshot snapshot) => OpenSaveLocation(snapshot, activate: true);
    internal void OpenSaveLocation(SaveLocationUiSnapshot snapshot, bool activate) => (saveLocationDialog ??= new(commands, log, console, activate)).Show(snapshot);
    internal nint SaveLocationHandle => saveLocationDialog?.Handle ?? 0;
    private SpeedDialog? speedDialog;
    public void OpenSpeedDialog(SpeedDialogSnapshot snapshot) => OpenSpeedDialog(snapshot, activate: true);
    internal void OpenSpeedDialog(SpeedDialogSnapshot snapshot, bool activate) => (speedDialog ??= new(commands, log, console, activate)).Show(snapshot);
    internal nint SpeedHandle => speedDialog?.Handle ?? 0;
    private AudioDialog? audioDialog;
    public void OpenAudioDialog(AudioDialogSnapshot snapshot) => OpenAudioDialog(snapshot, activate: true);
    internal void OpenAudioDialog(AudioDialogSnapshot snapshot, bool activate) => (audioDialog ??= new(commands, log, console, activate)).Show(snapshot);
    internal nint AudioHandle => audioDialog?.Handle ?? 0;
    private AgentControlDialog? agentDialog;
    private AgentControlHost? agentHost;
    public void AttachAgentControl(AgentControlHost host) => agentHost = host;
    public void OpenAgentControl(AgentControlHost host) => OpenAgentControl(host, activate: true);
    internal void OpenAgentControl(AgentControlHost host, bool activate)
    {
        agentHost = host;
        (agentDialog ??= new(commands, log, console, host, activate)).Show();
    }
    internal nint AgentControlHandle => agentDialog?.Handle ?? 0;
    public void Dispose() { shuttingDown = true; cacheDialog?.Dispose(); snapshotDialog?.Dispose(); saveLocationDialog?.Dispose(); speedDialog?.Dispose(); audioDialog?.Dispose(); agentDialog?.Dispose(); Win32PathDialogs.CancelModal(Volatile.Read(ref modalReceiver)); PostMessageW(console, Shutdown, 0, 0); thread.Join(); ready.Dispose(); }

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
            Win32Theme.Prepare();
            console = Top(Ui[UiText.ConsoleTitle], 960, 600);
            using var watch = new Win32Theme.Watch(console);
            font = CreateFontW(-Scale(16), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
            CreateConsoleControls();
            Win32Theme.RefreshIfChanged(console, ref consoleThemeVersion);
            SetTimer(console, 1, 120, 0);
            ready.Set();
            var shortcut = new Win32ConsoleShortcut();
            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                if (shortcut.Consume(msg.Id, msg.W, msg.L))
                { if (shortcut.TakePress()) ChangeVisibility(); continue; }
                if (ConsolePreTranslate(ref msg) || EditorPreTranslate(ref msg)) continue;
                if (IsDialogMessageW(GetAncestor(msg.Window, 2), ref msg)) continue;
                TranslateMessage(ref msg); DispatchMessageW(ref msg);
            }
        }
        catch (Exception e) { startupError = e; log.Write(LogLevel.Error, LogSource.Player, "Developer UI: " + e.Message); }
        finally
        {
            ready.Set();
            if (editor != 0) DestroyWindow(editor);
            if (console != 0) { Win32Theme.ReleaseClassBrush(console); DestroyWindow(console); }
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
    /// <summary>Lets an IME composition or a multiline edit keep a key instead of a tool shortcut.</summary>
    private static void DispatchNormally(ref Message msg) { TranslateMessage(ref msg); DispatchMessageW(ref msg); }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProc(nint hwnd, uint msg, nuint w, nint l)
    {
        try
        {
            if (current is { } inspector && hwnd == inspector.batchWindow && inspector.BatchMessage(msg, w, l) is { } batchResult) return batchResult;
            if (current is { } ui && (hwnd == ui.console || hwnd == ui.editor))
            {
                switch (msg)
                {
                    case Toggle: ui.ChangeVisibility(); return 0;
                    case Inspect: ui.ShowEditor(activate: w == 0); return 0;
                    case Win32Theme.RefreshMessage: ui.RefreshThemes(); return 0;
                    case Shutdown:
                        if (ui.modalReceiver != 0) Win32PathDialogs.CancelModal(ui.modalReceiver); else PostQuitMessage(0);
                        return 0;
                    case Close: ShowWindow(hwnd, 0); return 0;
                    case Timer: ui.Tick(); return 0;
                }
                if ((hwnd == ui.console ? ui.ConsoleMessage(msg, w, l) : ui.EditorMessage(msg, w, l)) is { } handled) return handled;
                if (Win32Theme.HandleWindowMessage(hwnd, msg, w, l, hwnd == ui.console ? ui.consoleFont : 0) is { } themed) return themed;
            }
        }
        catch (Exception e) { if (current is { } ui) ui.log.Write(LogLevel.Error, LogSource.Console, ui.Ui.Format(UiText.Failure, e.Message)); }
        return DefWindowProcW(hwnd, msg, w, l);
    }

    private (int Pad, int Line, int Gap, int Width, int Height) Metrics(nint hwnd)
    {
        GetClientRect(hwnd, out var rect);
        int pad = Scale(8);
        return (pad, Scale(30), Scale(6), Math.Max(1, rect.Right - 2 * pad), rect.Bottom);
    }
    private static void Move(nint hwnd, int x, int y, int w, int h) => MoveWindow(hwnd, x, y, Math.Max(1, w), Math.Max(1, h), true);
    private void Tick()
    {
        RefreshThemes();
        bool languageChanged = displayedChinese != Ui.Chinese;
        displayedChinese = Ui.Chinese;
        ConsoleTick(languageChanged);
        EditorTick(languageChanged);
    }
    private void RefreshThemes()
    {
        Win32Theme.RefreshIfChanged(console, ref consoleThemeVersion);
        if (editor != 0 && editorThemeVersion != UiTheme.Version) { Win32Theme.SetDividerStyle(snapshotRule); UpdateNotice(); }
        Win32Theme.RefreshIfChanged(editor, ref editorThemeVersion);
        Win32Theme.RefreshIfChanged(batchWindow, ref batchThemeVersion);
    }
}
