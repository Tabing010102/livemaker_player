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
    private readonly RaylibLog rayLog;
    private readonly PerformanceSettings? settings;
    private IDebugWindows? windows;
    private DebugSession? session;
    private readonly DialogSlot? dialogs;
    private readonly SnapshotCommands? snapshots;
    private readonly SaveLocationController? saveLocations;
    private readonly Func<DebugCommandQueue, PlayerLog, DialogSlot?, IDebugWindows?>? windowFactory;
    private bool GameDialogOpen() => vm.SystemHost is PlayerSystemHost { DialogOpen: true } || dialogs?.Busy == true;
    internal bool ConsoleVisible => windows?.ConsoleVisible == true;
    internal AgentControlHost? AgentControl => session?.AgentControl;
    internal DebugSession? Session => session;

    public GameDebugger(GameOptions options, LmVm vm, PlayerLog log, Win32ConsoleShortcut? shortcut, PlayerCommands? player, RaylibLog rayLog, ConsoleLocale locale, DialogSlot? dialogs = null, PlayerPathCommands? paths = null,
        PerformanceSettings? settings = null, DebugCommandQueue? offscreenConsole = null, SnapshotCommands? snapshots = null, SaveLocationController? saveLocations = null,
        Func<DebugCommandQueue, PlayerLog, DialogSlot?, IDebugWindows?>? windowFactory = null)
    {
        this.vm = vm; this.log = log; this.snapshots = snapshots; this.saveLocations = saveLocations;
        this.shortcut = shortcut; this.player = player; this.rayLog = rayLog;
        this.locale = locale; this.dialogs = dialogs; this.settings = settings;
        this.windowFactory = windowFactory;
        log.View = new(options.ConsoleLevel);
        if ((offscreenConsole ?? options.DebugCommands) is { } port) { port.Locale = locale; port.GameDialogOpen = GameDialogOpen; session = new(vm, port, log) { Player = player, RayLog = rayLog, Paths = paths, Settings = settings, Snapshots = snapshots, SaveLocations = saveLocations }; }
        else if (options.DebugConsole && options.AllowsDeveloperWindows) Toggle();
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
            if (session is null)
            {
                session = new(vm, queue, log, windows.OpenInspector) { ToggleConsole = windows.ToggleConsole, OpenCache = windows.OpenCache, OpenSnapshots = windows.OpenSnapshots,
                    Player = player, RayLog = rayLog, Settings = settings, Snapshots = snapshots, SaveLocations = saveLocations };
            }
            else session.AttachWindows(windows);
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

    internal void AttachAgentControl(AgentControlHost host)
    {
        if (session is null)
        {
            var queue = new DebugCommandQueue { Locale = locale, GameDialogOpen = GameDialogOpen };
            session = new(vm, queue, log) { Player = player, RayLog = rayLog, Settings = settings, Snapshots = snapshots, SaveLocations = saveLocations };
        }
        session?.AgentControl = host;
        windows?.AttachAgentControl(host);
        host.AttachWindow(() => windows?.OpenAgentControl(host));
    }
    internal DebugReply? ExecuteConsole(string command) => session?.Command(command);

    public void Dispose() { session?.Dispose(); windows?.Dispose(); }
    internal LiveMaker.Core.Localization.TranslationSession? InspectorTranslations { get; set; }
    internal SessionLock[] CaptureLocks() => session?.Variables.CaptureLocks() ?? [];
    internal void Rebind(GameWorld world, VariableInspector variables)
    {
        vm = world.Vm; InspectorTranslations = world.Translations; session?.Rebind(vm, variables);
    }
}
