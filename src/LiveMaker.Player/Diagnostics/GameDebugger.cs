using LiveMaker.Core.Vm;
using LiveMaker.Player.Input;
using LiveMaker.Player.Shell;
using LiveMaker.Player.Snapshots;
using LiveMaker.Player.Control;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Platform port. A backend gets only a command queue and structured logs, never a live VM.</summary>
internal interface IDebugWindows : IDisposable
{
    bool ConsoleVisible { get; }
    void Poll() { }
    void ToggleConsole();
    void OpenInspector();
    void OpenCache(CacheDialogSnapshot snapshot);
    void OpenSpeedDialog(SpeedDialogSnapshot snapshot);
    void OpenAudioDialog(AudioDialogSnapshot snapshot);
    Task OpenSnapshots(string directory, string reply);
    void OpenSaveLocation(SaveLocationUiSnapshot snapshot);
    void AttachAgentControl(AgentControlHost host) { }
    void OpenAgentControl(AgentControlHost host) { }
}

internal sealed class GameDebugger : IDisposable
{
    private LmVm vm;
    private readonly PlayerLog log;
    private readonly Win32ConsoleShortcut? shortcut;
    private readonly ConsoleLocale locale;
    private readonly PlayerCommands? player;
    private readonly PlayerPathCommands? paths;
    private readonly RaylibLog rayLog;
    private readonly PerformanceSettings? settings;
    private IDebugWindows? windows;
    private DebugSession? session;
    private bool restartPending;
    private Func<string>? restartGame;
    private readonly DialogSlot? dialogs;
    private readonly SnapshotCommands? snapshots;
    private readonly SaveLocationController? saveLocations;
    private readonly Func<DebugCommandQueue, PlayerLog, DialogSlot?, IDebugWindows?>? windowFactory;
    private bool GameDialogOpen() => vm.SystemHost is PlayerSystemHost { DialogOpen: true } || dialogs?.Busy == true;
    internal bool ConsoleVisible => windows?.ConsoleVisible == true;
    internal AgentControlHost? AgentControl { get; private set; }
    internal DebugSession? Session => session;
    internal Func<string>? RestartGame
    {
        get => restartGame;
        set { restartGame = value; if (session is not null) session.RestartGame = value; }
    }

    public GameDebugger(GameOptions options, LmVm vm, PlayerLog log, Win32ConsoleShortcut? shortcut, PlayerCommands? player, RaylibLog rayLog, ConsoleLocale locale, DialogSlot? dialogs = null, PlayerPathCommands? paths = null,
        PerformanceSettings? settings = null, DebugCommandQueue? offscreenConsole = null, SnapshotCommands? snapshots = null, SaveLocationController? saveLocations = null,
        Func<DebugCommandQueue, PlayerLog, DialogSlot?, IDebugWindows?>? windowFactory = null)
    {
        this.vm = vm; this.log = log; this.snapshots = snapshots; this.saveLocations = saveLocations;
        this.shortcut = shortcut; this.player = player; this.rayLog = rayLog;
        this.locale = locale; this.dialogs = dialogs; this.settings = settings;
        this.windowFactory = windowFactory; this.paths = paths;
        log.View = new(options.ConsoleLevel);
        if ((offscreenConsole ?? options.DebugCommands) is { } port) session = CreateSession(port);
        else if (options.DebugConsole && options.AllowsDeveloperWindows) Toggle();
    }

    private DebugSession CreateSession(DebugCommandQueue queue)
    {
        queue.Locale = locale; queue.GameDialogOpen = GameDialogOpen;
        var created = new DebugSession(vm, queue, log)
        {
            Player = player, RayLog = rayLog, Paths = paths, Settings = settings, Snapshots = snapshots,
            SaveLocations = saveLocations, RestartGame = restartGame, AgentControl = AgentControl
        };
        AgentControl?.AttachSession(created, snapshots);
        return created;
    }

    internal void Toggle()
    {
        if (windows is null)
        {
            var queue = session?.CommandQueue ?? new DebugCommandQueue { Locale = locale, GameDialogOpen = GameDialogOpen };
            try
            {
                if (windowFactory is not null) windows = windowFactory(queue, log, dialogs);
                else if (OperatingSystem.IsWindows()) windows = new Win32DebugWindows(queue, log, dialogs);
#if MAC_TOOLS
                else if (OperatingSystem.IsMacOS()) windows = new MacDebugWindows(queue, log, dialogs);
#endif
                else return;
            }
            catch (InvalidOperationException ex) { log.Write(LogLevel.Error, LogSource.Player, ex.Message); return; }
            if (windows is null) return;
            if (saveLocations is not null) saveLocations.OpenWindow = snapshot => windows.OpenSaveLocation(snapshot);
            session ??= CreateSession(queue);
            session.AttachWindows(windows);
            if (player is not null)
            {
                player.OpenSpeedDialog = windows.OpenSpeedDialog;
                player.OpenAudioDialog = windows.OpenAudioDialog;
            }
            if (session.AgentControl is { } agent)
            {
                windows.AttachAgentControl(agent);
                agent.AttachWindow(() => windows?.OpenAgentControl(agent));
            }
            log.Write(LogLevel.Info, LogSource.Console, locale[UiText.Ready]);
        }
        windows.ToggleConsole();
    }

    public void BetweenFrames()
    {
        while (shortcut?.TakePress() == true) Toggle();
        if (restartPending)
        {
            restartPending = false;
            if (restartGame is not null)
            {
                log.Write(LogLevel.Info, LogSource.Console, "> restart");
                try { log.Write(LogLevel.Info, LogSource.Console, restartGame()); }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    log.Write(LogLevel.Error, LogSource.Console, e is FormatException ? e.Message : locale.Format(UiText.RestartFailed, e.Message));
                }
            }
            return;
        }
        if (session is not null) session.Variables.Package = InspectorTranslations?.Package;
        // Native tool windows only enqueue work here; a snapshot request still runs first in the frame.
        windows?.Poll();
        if (session is { AtPresentedFrame: true })
        {
            var previous = vm; session.RunPending();
            if (vm == previous) session.Variables.MaintainLocks();
        }
        else { session?.Variables.MaintainLocks(); session?.RunPending(); }
        if (windows is not null) player?.CountFrame();
    }

    internal void AttachAgentControl(AgentControlHost host, bool deferSession = false)
    {
        AgentControl = host;
        if (session is not null)
        {
            session.AgentControl = host; host.AttachSession(session, snapshots);
        }
        else if (!deferSession) session = CreateSession(new());
        windows?.AttachAgentControl(host);
        host.AttachWindow(() => windows?.OpenAgentControl(host));
    }
    internal DebugReply? ExecuteConsole(string command) => session?.Command(command);

    internal void RequestRestart()
    {
        if (session is not null) _ = session.CommandQueue.Submit("restart");
        else restartPending = true;
    }

    public void Dispose() { session?.Dispose(); windows?.Dispose(); }
    internal LiveMaker.Core.Localization.TranslationSession? InspectorTranslations { get; set; }
    internal SessionLock[] CaptureLocks() => session?.Variables.CaptureLocks() ?? [];
    internal void Rebind(GameWorld world, VariableInspector variables)
    {
        vm = world.Vm; InspectorTranslations = world.Translations; session?.Rebind(vm, variables);
    }
}
