using LiveMaker.Core.Vm;
using LiveMaker.Player.Input;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Platform port. A backend gets only a command queue and structured logs, never a live VM.</summary>
internal interface IDebugWindows : IDisposable
{
    void ToggleConsole();
    void OpenInspector();
}

internal sealed class GameDebugger : IDisposable
{
    private readonly LmVm vm;
    private readonly PlayerLog log;
    private readonly Win32ConsoleShortcut? shortcut;
    private IDebugWindows? windows;
    private DebugSession? session;

    public GameDebugger(GameOptions options, LmVm vm, PlayerLog log, Win32ConsoleShortcut? shortcut)
    {
        this.vm = vm; this.log = log;
        this.shortcut = shortcut;
        log.View = new(options.ConsoleLevel);
        if (options.DebugCommands is { } port) session = new(vm, port, log);
        if (options.DebugConsole && shortcut is not null) Toggle();
    }

    private void Toggle()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (windows is null)
        {
            var queue = new DebugCommandQueue();
            try { windows = new Win32DebugWindows(queue, log); }
            catch (InvalidOperationException ex) { log.Write(LogLevel.Error, LogSource.Player, ex.Message); return; }
            session = new(vm, queue, log, windows.OpenInspector);
            log.Write(LogLevel.Info, LogSource.Console, "Debug console ready. Type help for commands; vars opens the variable inspector.");
        }
        windows.ToggleConsole();
    }

    public void BetweenFrames()
    {
        while (shortcut?.TakePress() == true) Toggle();
        session?.RunPending();
    }

    public void Dispose() { session?.Dispose(); windows?.Dispose(); }
}
