using LiveMaker.Core.Vm;
using LiveMaker.Player.Shell;
using Raylib_cs;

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
    private readonly bool interactive;
    private IDebugWindows? windows;
    private DebugSession? session;
    private bool swallowKey;

    public GameDebugger(GameOptions options, LmVm vm, PlayerLog log)
    {
        this.vm = vm; this.log = log;
        interactive = options.AllowsDeveloperWindows && OperatingSystem.IsWindows();
        log.View = new(options.ConsoleLevel);
        if (options.DebugCommands is { } port) session = new(vm, port, log);
        if (options.DebugConsole && interactive) Toggle();
    }

    private void Toggle()
    {
        if (!interactive || !OperatingSystem.IsWindows()) return;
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

    public PlayerInput BetweenFrames(PlayerInput input)
    {
        const int key = (int)KeyboardKey.F3; // F12 is raylib's own screenshot key, even with modifiers.
        if (interactive && input.PressedKeys.Contains(key) && input.DownKeys.Any(k => k is 341 or 345))
        { Toggle(); swallowKey = true; }
        session?.RunPending();
        if (!swallowKey) return input;
        swallowKey = input.DownKeys.Contains(key);
        return input with { PressedKeys = input.PressedKeys.Where(k => k != key).ToArray(), DownKeys = input.DownKeys.Where(k => k != key).ToArray(),
            ReleasedKeys = input.ReleasedKeys.Where(k => k != key).ToArray() };
    }

    public void Dispose() { session?.Dispose(); windows?.Dispose(); }
}
