using System.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Text;
using LiveMaker.Player.Audio;
using LiveMaker.Player.Automation;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Snapshots;
using LiveMaker.Player.Control;
using LiveMaker.Media.Diagnostics;
using Raylib_cs;

namespace LiveMaker.Player;

/// <summary>Deterministic scripted input/capture hook. The application still owns the bounded window lifetime.</summary>
public sealed class GameFrame(LmVm vm, ScenePresenter presenter, SceneInput input, long now)
{
    public LmVm Vm { get; } = vm;
    public ScenePresenter Presenter { get; } = presenter;
    public SceneInput Input { get; } = input;
    public long Now { get; } = now;
    public long GameTime { get; init; } = now;
    public string? CaptureName { get; set; }
    public bool Stop { get; set; }
    public PlayerWindow? Window { get; init; }
    internal long PresentCount { get; init; }
    public Action<PlayerInput>? InputRouter { get; init; }
    public Func<bool>? IsInputBlocked { get; init; }
    internal LocalizationOverlay Localization { get; init; } = null!;
}
public sealed record GameCapture(string Kind, string Path, long TimeMs, string Text, int TextElements, int TextPixels)
{
    public IReadOnlyList<ScenarioControl> Controls { get; init; } = [];
}
public sealed record GameRunResult(VmState State, long TimeMs, long Instructions, int Width, int Height, IReadOnlyList<GameCapture> Captures, IReadOnlyList<string> Selections, IReadOnlyList<string> Errors, IReadOnlyList<string> Missing)
{
    public ScenarioReport? Scenario { get; init; }
    public double StartupMs { get; init; }
    public double WallMs { get; init; }
    public string Title { get; init; } = "";
    public string Cursor { get; init; } = "";
    public int LoadedCursors { get; init; }
    public bool Fullscreen { get; init; }
    public float DpiScale { get; init; }
    public IReadOnlyList<string> LocalizationChanges { get; init; } = [];
    public VmCoverageReport? Coverage { get; init; }
    public IReadOnlyList<ResourceNotice> ResourceNotices { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public long SelectionCount { get; init; }
    public IReadOnlyList<SplashResult> Splash { get; init; } = [];
}

public static class GameApplication
{
    public static int Run(string[] args, PlayerLog? log = null) => Run(args, log, null);
    internal static int Run(string[] args, PlayerLog? log, Action? startupFailed, Action<string, string>? showFault = null)
    {
        if (args.Length == 0 || args.Any(a => a is "--help" or "-h"))
        {
            Console.WriteLine(PlayerCommandLine.Help);
            return 0;
        }
        GameOptions? options = null; bool started = false;
        try
        {
            options = PlayerCommandLine.Parse(args);
            var result = Execute(options, log, () => started = true);
            Console.WriteLine(PlayerReports.Serialize(result));
            return result.State == VmState.Faulted || result.Scenario is { Status: not "passed" } || options.ExitAfterPages > result.Captures.Count(c => c.Kind == "page") ? 1 : 0;
        }
        catch (Exception ex)
        {
            if (log is null) Console.Error.WriteLine(ex); else log.Write(LogLevel.Error, LogSource.Player, ex.ToString());
            if (options != null && !started)
            {
                GameOpening.Fault(options, ex, log?.FilePath, showFault);
                startupFailed?.Invoke();
            }
            return 1;
        }
    }
    public static GameRunResult Execute(GameOptions options, PlayerLog? log = null) => Execute(options, log, null);
    // The offscreen acceptance host supplies the F3 port without activating a native window. The
    // public --hidden / automation policy is always decided from the original, unmodified options.
    internal static GameRunResult Execute(GameOptions options, PlayerLog? log, Action? started, DebugCommandQueue? offscreenConsole = null,
        Func<DebugCommandQueue, PlayerLog, DialogSlot?, IDebugWindows?>? offscreenWindows = null)
    {
        PlayerCommandLine.Validate(options);
        log ??= new PlayerLog(stdout: Console.Out, stderr: Console.Error);
        var consoleLocale = ConsoleLocale.Create(options.ConsoleLanguage);
        var location = SaveLocationResolver.Resolve(options.Game, options.SaveDirectory, options.SaveMode,
            warn: message => log.Write(LogLevel.Warn, LogSource.Save, message));
        var saveDirectory = location.SaveDirectory;
        var dataDirectory = location.DataDirectory;
        var resourceSaveDirectory = location.ResourceSaveDirectory;
        bool offscreen = offscreenConsole is not null || offscreenWindows is not null;
        if (location.IsFallback && Environment.UserInteractive && options.AllowsDeveloperWindows && !offscreen)
        {
            string message = consoleLocale.Format(UiText.SaveLocFallbackMsg, location.RequestedSaveDirectory, location.SaveDirectory);
            if (OperatingSystem.IsWindows()) NativeSystemDialogs.Message(0, message, consoleLocale[UiText.SaveLocFallbackTitle]);
#if MAC_TOOLS
            else if (OperatingSystem.IsMacOS()) MacDialogs.Alert(consoleLocale[UiText.SaveLocFallbackTitle], message);
#endif
        }
        void FontWarning(string message) => log.Write(LogLevel.Warn, LogSource.Resource, message);
        var fontSettings = PlayerFontSettings.ForGame(options, dataDirectory, FontWarning, message => log.Write(LogLevel.Info, LogSource.Resource, message), consoleLocale);
        var settings = new PerformanceSettings(options, dataDirectory, fontSettings, s => log.Write(LogLevel.Warn, LogSource.Player, s), s => log.Write(LogLevel.Info, LogSource.Player, s), locale: consoleLocale);
        if (OperatingSystem.IsWindows()) UiTheme.Set(settings.Theme.Value);
        log.FileMinimum = settings.FileLevel.Value;
        PlayerDataPaths.Current.ReportOnce(consoleLocale.Chinese, s => log.Write(LogLevel.Warn, LogSource.Player, s));
        using var rayLog = new RaylibLog(log, settings.RayLevel.Value);
        var totalClock = Stopwatch.StartNew();
        using var perf = options.PerfLog is null ? null : new PerformanceLog(options.PerfLog, options.PerfIntervalMs);
        double stageStart = 0;
        void Startup(string stage) { double end = totalClock.Elapsed.TotalMilliseconds; perf?.Startup(stage, end - stageStart); stageStart = end; }
        var scenarioDocument = options.Scenario is null ? null : ScenarioDocument.Load(options.Scenario);
        var scenario = scenarioDocument is null ? null : new ScenarioRunner(scenarioDocument);
        var scenarioHost = scenario is null ? null : new GameScenarioHost();
        long exitMs = scenarioDocument?.TimeoutMs ?? options.ExitMs;
        long wallTimeout = options.WallTimeoutMs > 0 ? options.WallTimeoutMs : scenario is not null ? 120000 : 0;
        var encoding = new LmEncoding(options.Encoding);
        string gamePath = Path.GetFullPath(options.Game);
        PendingMount OpenMount() => new(GameFileSystem.Open(gamePath, saveDirectory: resourceSaveDirectory, encoding: encoding.GameEncoding,
            translationsDirectory: options.TranslationsDirectory, dataDirectory: dataDirectory));
        using var initialMount = OpenMount();
        var files = initialMount.Files;
        foreach (string pack in options.AssetPacks.Concat(fontSettings?.RestoreAssetPacks() ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(pack))
            {
                if (options.AssetPacks.Contains(pack, StringComparer.OrdinalIgnoreCase)) throw new DirectoryNotFoundException(pack);
                log.Write(LogLevel.Warn, LogSource.Resource, $"Saved media pack not found: {pack}"); continue;
            }
            files.MountAssetPack(pack);
        }
        string agentSettingsPath = LiveMaker.Core.Control.AgentControlSettingsStore.PathFor(Core.Host.PlayerDataPaths.Root);
        bool persistedAgentControl = File.Exists(agentSettingsPath) && LiveMaker.Core.Control.AgentControlSettingsStore.Load(Core.Host.PlayerDataPaths.Root) is { } persisted &&
            (persisted.CliEnabled || persisted.McpEnabled || persisted.HttpEnabled);
        bool snapshotLayers = options.AllowsDeveloperWindows || options.DebugCommands is not null || offscreenConsole is not null ||
            options.ControlEnabled == true || options.McpEnabled == true || options.McpHttpEnabled == true || persistedAgentControl;
        var scripts = new VfsScriptSource(files, encoding, deferText: true, trackContent: snapshotLayers);
        var translations = new TranslationSession(files, scripts, encoding);
        string? language = fontSettings is null ? options.Language : fontSettings.Restore(translations, options.Language);
        translations.Select(language == "original" ? null : language);
        Lazy<MeltySynth.SoundFont?> PrepareBank(GameFileSystem mount) => MidiBank.ForGame(new(options.MidiBank, options.SoundFont, AppContext.BaseDirectory, mount.GameDirectory), mount,
            line => log.Write(LogLevel.Info, LogSource.Audio, line), warning => log.Write(LogLevel.Warn, LogSource.Audio, warning));
        var midiBank = PrepareBank(files);
        var project = VmProjectLoader.Load(files, encoding);
        Startup("vfs-project-translations");
        var warnings = new List<string>();
        Action<string> ReportTo(List<string> destination) => warning => { destination.Add(warning); log.Write(LogLevel.Warn, LogSource.Resource, warning); };
        var resourceWarning = ReportTo(warnings);
        int width = project?.Width ?? 800, height = project?.Height ?? 600;
        bool explicitSize = options.Width > 0 || options.Height > 0;
        var initialSize = WindowSizing.Size(width, height, !explicitSize && settings.Scale.Source == UiText.PsSaved ? WindowSizing.FitSaved(width, height, settings.Scale.Value) : settings.Scale.Value);
        var consoleShortcut = Win32ConsoleShortcut.ForGame(options);
        using var window = new PlayerWindow(width, height, options.Width > 0 ? options.Width : initialSize.Width, options.Height > 0 ? options.Height : initialSize.Height,
            options.Hidden || offscreen, project?.ProjectName.Text, consoleShortcut, () => translations.Package?.Manifest.WindowTitle);
        window.RestoreSize(options, settings.Scale, initial: true);
        if (options.AllowsDeveloperWindows) window.ScaleSelected = settings.RememberScale;
        window.SetFullscreen(options.Fullscreen);
        bool pauseInactive = FocusPolicy.PauseOnInactive(options, files, encoding);
        Startup("window");
        var fontCatalog = SystemFontCatalog.ScanSystem(Path.Combine(options.FontCacheDirectory ?? Path.Combine(dataDirectory, "cache"), "fonts.json"));
        foreach (var message in fontCatalog.Diagnostics) log.Write(LogLevel.Debug, LogSource.Resource, message);
        Startup("font-catalog");
        var cacheLifetime = new CacheLifetime { FrameMilliseconds = 0, IdleSeconds = settings.IdleSeconds.Value };
        var dialogs = new DialogSlot();
        using var paths = OperatingSystem.IsWindows() && options.AllowsDeveloperWindows ? new Win32PathDialogs(window.Handle, dialogs) : null;
        GameDebugger? debugHost = null;
        VmSaveStore OpenSaves(GameFileSystem mount) => new(encoding, dataDirectory, mount.GameDirectory, saveFilePath: location.SaveFilePath, originalBackupPath: location.OriginalBackupPath);
        GameWorld CreateWorld(PendingMount mount, VfsScriptSource source, TranslationSession translation, Action<LmVm> initialize,
            LpbProject? config, Lazy<MeltySynth.SoundFont?> bank, Action<string> warn, bool detachOnFailure, SnapshotLocale? selection = null, SessionScheduler? scheduler = null) =>
            new(options, mount.Take(), source, translation, encoding, window, fontCatalog, cacheLifetime, settings, bank, log, perf, warn,
                FontWarning, fontSettings, consoleLocale, dialogs, paths, initialize,
                (config?.Width ?? 800, config?.Height ?? 600), detachOnFailure, selection, scheduler, () => debugHost?.Toggle());
        StartupPresentation ColdStart(LmVm fresh, GameFileSystem mount, TranslationSession translation, VmSaveStore normal,
            LpbProject? config, Action<string> warn, int? loadSlot)
        {
            fresh.AttachSaves(normal);
            if (config is not null) fresh.LoadProject(config);
            return StartupPresentation.Create(options.NoSplash ? null : translation.Package?.Manifest.Splash,
                config?.Width ?? 800, config?.Height ?? 600, mount, encoding.GameEncoding, warn, () =>
                {
                    fresh.Start(config?.InitialScript.Text ?? "ゲームメイン.lsb");
                    if (loadSlot is { } slot && !fresh.LoadGame(slot)) throw new InvalidDataException($"Save slot {slot} is unavailable.");
                    fresh.Expressions.Resolve("@FullScr")!.Set(window.Fullscreen);
                    if (loadSlot is not null) translation.RefreshAfterLoad(fresh);
                });
        }
        StartupPresentation startup = null!;
        using var owner = new GameWorldOwner(CreateWorld(initialMount, scripts, translations, initial =>
        {
            Startup("renderer-audio");
            startup = ColdStart(initial, files, translations, OpenSaves(files), project, resourceWarning, options.LoadSlot);
        }, project, midiBank, resourceWarning, detachOnFailure: false));
        var world = owner.Current;
        var vm = world.Vm; var presenter = world.Presenter; var renderer = world.Renderer; var media = world.Media;
        var text = world.Text; var fonts = world.Fonts; var audio = world.Audio; var input = world.Input; var localization = world.Overlay;
        var masterAudio = settings.MasterAudio;
        masterAudio.Rebind(audio.Mixer);
        using var output = audio.VirtualClock ? null : new RaylibAudioOutput(audio.Mixer);
        PresentationList? beforeFlip = null, beforeLoad = null;
        var pages = new Queue<(VmTraceEntry Entry, PresentationList Scene, IReadOnlyList<ScenarioControl> Controls)>();
        int visiblePages = 0;
        bool capturePages = scenario is not null ? scenarioDocument?.CapturePages == true : options.ScreenshotDirectory is not null || options.ExitAfterPages > 0;
        var selections = new List<string>();
        long selectionCount = 0;
        void ObserveTrace(VmTraceEntry entry)
        {
            if (entry.Kind == "choice")
            {
                selectionCount++;
                if (selections.Count == 1024) selections.RemoveAt(0);
                selections.Add(entry.Detail);
            }
            if (entry.Kind != "page" || vm.Scene.Find(entry.Sender ?? "") is not { } owner) return;
            visiblePages++;
            if (!capturePages) return;
            var pageScene = presenter.Build(updateHits: false, retainMovieFrames: true);
            if (pageScene.Items.OfType<TextItem>().Any(t => ReferenceEquals(t.Layout, text.Layout(owner)) && t.Layout.RevealCount > 0)) pages.Enqueue((entry, pageScene, GameScenarioHost.CaptureControls(vm)));
        }
        void ConnectEvents()
        {
            vm.BeforeAnimatedFlip += () => beforeFlip = vm.InAfterLoadCallback ? presenter.Build(updateHits: false, retainMovieFrames: true) : null;
            vm.BeforeDeferredLoad += () => beforeLoad = presenter.Build(updateHits: false, retainMovieFrames: true);
            vm.Diagnostics.Trace += ObserveTrace;
        }
        ConnectEvents();
        var captures = new List<GameCapture>();
        var clock = Stopwatch.StartNew(); long nextClick = options.AutoClickAfterMs; bool titleTaken = false; int pageCount = 0;
        var playbackClock = new PlaybackClock();
        if (options.IsInteractive)
        {
            if (options.SpeedMax) playbackClock.SetMax(); else playbackClock.SetRate(options.Speed);
        }
        var captureTimes = new Queue<long>(options.CaptureTimesMs.Order());
        FlipState? lastFlip = null;
        using var framePacer = OperatingSystem.IsWindows() && !options.VirtualTime ? new FramePacer() : null;
        Action<int> limitFrames = framePacer is null ? Raylib.SetTargetFPS : framePacer.SetTargetFps;
        if (framePacer is not null) Raylib.SetTargetFPS(0);
        limitFrames(options.VirtualTime ? 0 : settings.FrameCap.Value);
        renderer.Render(TimeSpan.Zero);
        Startup("vm-initialization-blank-frame");
        double startupMs = totalClock.Elapsed.TotalMilliseconds;
        GameFrame? lastFrame = null;
        var perfTitle = PerformanceTitle.Create(options, window.Caption, () => new(vm.Project?.ProjectName.Text, vm.InstructionCount, vm.State, vm.Location),
            fontStorage: () => fonts.StorageStatistics);
        var recent = options.AllowsDeveloperWindows ? new RecentGames(s => log.Write(LogLevel.Warn, LogSource.Player, s)) : null;
        recent?.Started(options.Game, project?.ProjectName.Text, translations.Package?.Manifest.DisplayName, DateTimeOffset.Now);
        var screenshots = new GameScreenshots(dataDirectory, path => renderer.SavePng(path), name => localization.Notify(consoleLocale.Format(UiText.Shot, name)));
        var saveLocations = new SaveLocationController(location);
        void OpenGame(string path)
        {
            try { GameOpening.Open(path, debugHost?.ConsoleVisible == true, info => (Process.Start(info) ?? throw new IOException("Could not start Player.")).Dispose(), window.RequestClose); }
            catch (Exception e) { throw new FormatException(consoleLocale.Format(UiText.Failure, e.Message.Split(['\r', '\n'], 2)[0]), e); }
        }
        var pathCommands = new PlayerPathCommands(localization, screenshots, OpenGame);
        Dictionary<string, CacheStatistics> CacheStats() => new() { ["images"] = media.Statistics, ["textures"] = renderer.TextureStatistics, ["audio"] = audio.Statistics,
            ["fontAtlases"] = renderer.FontAtlasStatistics, ["fontFaces"] = fonts.Statistics, ["renderTargets"] = renderer.RenderTargetStatistics };
        using var recording = perfTitle is null ? null : new PerformanceRecording(PerformanceRecording.DirectoryForLog(log.FilePath ?? options.Log), () => window.Title,
            () => new(vm.Now, vm.InstructionCount, visiblePages, vm.Location?.ToString()), CacheStats, TimeProvider.System);
        PlayerCommands? controls = null; PlaybackTuning? tuning = null;
        PlaybackScheduler? playbackScheduler = null;
        if (perfTitle is not null)
        {
            playbackScheduler = new(playbackClock, perfTitle, static start => Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            tuning = new(playbackClock, limitFrames, enabled =>
            {
                if (enabled) Raylib.SetWindowState(ConfigFlags.VSyncHint); else Raylib.ClearWindowState(ConfigFlags.VSyncHint);
            }, perfTitle.SetTiming, settings);
            tuning.Restore();
            var commands = new PerformanceCommands(settings, recording!, CacheStats, b =>
            {
                bool lower = b.Image < media.BudgetBytes || b.Texture < renderer.TextureBudgetBytes;
                cacheLifetime.IdleSeconds = settings.IdleSeconds.Value;
                media.BudgetBytes = b.Image; renderer.TextureBudgetBytes = b.Texture; audio.BudgetBytes = b.Audio; renderer.FontAtlasBudgetBytes = b.Atlas;
                if (lower) SceneResources.Trim(vm.Scene, media, renderer); // Last frame's pins are still intact.
            }, () => explicitSize && !settings.Scale.Edited ? window.Viewport.Scale / window.Dpi.X : window.SelectedScale, explicitSize, () =>
            {
                log.FileMinimum = settings.FileLevel.Value; rayLog.Minimum = settings.RayLevel.Value;
                tuning.Restore(); window.RestoreSize(options, settings.Scale, initial: false);
            });
            controls = new(window, perfTitle, localization, vm, tuning, saveDirectory, pathCommands, recent?.Read() ?? [], commands, dataDirectory, saveLocations, files, fontSettings);
            window.ToggleMute = () =>
            {
                masterAudio.ToggleMute();
                localization.Notify(PlayerCommands.AudioToast(commands, consoleLocale));
            };
        }
        bool presented = false, replaced = false, historicalDisplay = false, startupHintShown = false;
        (int Width, int Height)? restoreWindow = null;
        long virtualOffset = 0, frameTime = 0;
        PlaybackTime lastClock = playbackClock.Capture(0);
        FrozenSession Freeze()
        {
            var at = Stopwatch.GetTimestamp();
            var saved = world.Freeze(lastClock, debugHost?.CaptureLocks() ?? [], ReferenceEquals(lastFlip, vm.Flip), historicalDisplay, window.CaptureIme());
            options.SnapshotPause?.Invoke(Stopwatch.GetElapsedTime(at)); return saved;
        }
        (VfsScriptSource Source, TranslationSession Translation) Remount(GameFileSystem mount, bool rescan)
        {
            // Runtime removals also apply to packs originally supplied on the command line.
            var packs = files.AssetPacks.Select(p => p.Directory);
            if (rescan) packs = packs.Concat(fontSettings?.RestoreAssetPacks() ?? []);
            foreach (var pack in packs.Distinct(StringComparer.OrdinalIgnoreCase))
                if (Directory.Exists(pack)) mount.MountAssetPack(pack);
            var source = new VfsScriptSource(mount, encoding, deferText: true, trackContent: true);
            var translation = new TranslationSession(mount, source, encoding);
            translation.Discover();
            var known = translations.Sources.Languages;
            foreach (string root in translations.Sources.External)
            {
                if (rescan) translation.Sources.Add(root);
                translation.Sources.RememberOffline(root, known.Where(p => StringComparer.OrdinalIgnoreCase.Equals(p.Source, root))
                    .Select(p => (Path.GetRelativePath(root, p.Directory), p.DisplayName)));
            }
            return (source, translation);
        }
        GameWorld Publish(GameWorld next, VariableInspector inspector)
        {
            masterAudio.Rebind(next.Audio.Mixer); output?.UseMixer(next.Audio.Mixer);
            var previous = owner.Replace(next); world = next;
            files = world.Files; translations = world.Translations; scripts = world.Scripts; vm = world.Vm; presenter = world.Presenter;
            renderer = world.Renderer; media = world.Media; audio = world.Audio; fonts = world.Fonts; text = world.Text; input = world.Input; localization = world.Overlay;
            debugHost!.Rebind(world, inspector); controls?.Rebind(world); pathCommands.Rebind(world); ConnectEvents();
            beforeFlip = beforeLoad = null; pages.Clear(); lastFrame = null;
            window.ResetSessionCursors();
            return previous;
        }
        void PresentReplacement(GameWorld previous)
        {
            try { renderer.Present(); }
            finally
            {
                try { previous.Discard(); } catch (Exception e) { log.Write(LogLevel.Warn, LogSource.Player, e.ToString()); }
            }
            playbackClock.Restore(lastClock, clock.ElapsedMilliseconds);
            perfTitle?.ResetSession(); tuning?.Restore();
            if (perfTitle is null) window.Caption.Set(project?.ProjectName.Text, null, renderer.Viewport.Scale, playbackClock.Speed, isMax: playbackClock.IsMax);
            virtualOffset = lastClock.Now - frameTime; replaced = true; presented = !startup.Playing;
        }
        RestoreCandidate StageRestore(SnapshotMetadata metadata, Dictionary<string, byte[]> blocks)
        {
            var identity = metadata.Identity;
            var choice = identity.Locale;
            var state = ReadSnapshotState(() =>
            {
                var runtime = System.Text.Json.JsonSerializer.Deserialize(blocks["runtime"], SnapshotJson.Default.SessionData) ?? throw new InvalidDataException("Empty snapshot runtime.");
                if (runtime.Vm?.Scheduler is not { Budget: >= 1 and <= 10000, StackDepth: >= 1 and <= 256 }) throw new InvalidDataException("Invalid saved scheduler budget.");
                return runtime;
            });
            using var pending = OpenMount(); var mount = pending.Files;
            GameWorld? next = null;
            try
            {
                foreach (var path in identity.SelectedFiles) mount.MountSelectedFile(path);
                var (source, translation) = Remount(mount, rescan: false);
                translation.Select(choice.Language);
                VmSaveStore normal;
                try { normal = OpenSaves(mount); vm.WriteStatus(normal); }
                catch (Exception e) { throw new SnapshotRestoreFailure(UiText.SnapWhyBackup, e); }
                next = CreateWorld(pending, source, translation, fresh =>
                {
                    fresh.Options.TraceInstructions = vm.Options.TraceInstructions;
                    fresh.AttachSaves(normal); fresh.ContinuePersistentSession(vm); if (project is not null) fresh.LoadProject(project);
                }, project, midiBank, resourceWarning, detachOnFailure: true, choice, state.Vm.Scheduler);
                var inspector = ReadSnapshotState(() => next.Prepare(state, blocks, consoleLocale));
                if (state.HistoricalDisplay) next.HistoricalSummary = metadata.Text;
                return new(normal.Flush, () =>
                {
                    masterAudio.FlushPendingSave(clock.ElapsedMilliseconds, force: true);
                    var previous = Publish(next, inspector);
                    lastFlip = state.FlipRegistered ? vm.Flip : null; historicalDisplay = state.HistoricalDisplay; visiblePages = checked((int)Math.Min(int.MaxValue, vm.PageCount));
                    window.SetFullscreen(vm.Expressions.Resolve("@FullScr")!.Value.AsBool());
                    restoreWindow = (renderer.OutputWidth, renderer.OutputHeight) == (window.FramebufferWidth, window.FramebufferHeight) ? null : (window.FramebufferWidth, window.FramebufferHeight);
                    lastClock = state.Clock; startup.Resume(lastClock.Now, vm.Now);
                    window.RestoreIme(state.Ime, vm.FocusedControl); PresentReplacement(previous);
                }, () => { if (world != next) next.Discard(); });
            }
            catch { next?.Discard(); throw; }

            static T ReadSnapshotState<T>(Func<T> read)
            {
                try { return read(); }
                catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or EndOfStreamException or KeyNotFoundException
                    or ArgumentException or OverflowException or FormatException or IndexOutOfRangeException or NullReferenceException)
                {
                    throw new SnapshotRestoreFailure(UiText.SnapWhyDamaged, e);
                }
            }
        }
        using var snapshots = !snapshotLayers ? null : new SnapshotCommands(dataDirectory, new(options, () => files, fontCatalog),
            () => new(new(localization.Language, localization.FontOverride, localization.FontScale), translations.Sources.Languages.ToArray(), files.SelectedPaths),
            ignoreInput => world.Blocked(window, ignoreInput), () => presented && !startup.Playing, Freeze, StageRestore, s => log.Write(LogLevel.Debug, LogSource.Save, s), suspended =>
            {
                output?.SetSuspended(suspended || pauseInactive && !window.Focused && !localization.ChoosingPath);
                if (!suspended) playbackClock.Rebase(clock.ElapsedMilliseconds);
            });
        using var debugger = debugHost = new GameDebugger(options, vm, log, consoleShortcut, controls, rayLog, consoleLocale, dialogs, pathCommands, settings, offscreenConsole, snapshots, saveLocations, offscreenWindows) { InspectorTranslations = translations };
        using var agentControl = new AgentControlHost(options, options.Game, project?.ProjectName.Text, dataDirectory, log, command => debugHost?.ExecuteConsole(command));
        bool Paused() => agentControl.VmPausedByAgent || pauseInactive && !window.Focused && !localization.ChoosingPath;
        bool BackupBeforeRestart(bool wasComposing)
        {
            string reason;
            try
            {
                if (snapshots is null) return false;
                if (snapshots.SaveBeforeRestart(wasComposing) is not { } blocked) return true;
                reason = consoleLocale[blocked];
            }
            catch (Exception e) when (e is not OutOfMemoryException) { reason = e.Message.TrimEnd('.', '。', '\r', '\n'); }
            log.Write(LogLevel.Warn, LogSource.Save, consoleLocale.Format(UiText.RestartBackupSkipped, reason));
            return false;
        }
        string Restart()
        {
            if (localization.DialogOpen || localization.ChoosingPath) throw new FormatException(consoleLocale.Format(UiText.Unavailable, "restart"));
            output?.SetSuspended(true);
            GameWorld? next = null;
            try
            {
                if (!(options.ConfirmRestart?.Invoke() ?? GameOpening.ConfirmRestart(window.Handle, consoleLocale)))
                    return consoleLocale[UiText.RestartCancelled];

                // No live bindings or save files change while loading and rendering the candidate.
                using var pending = OpenMount(); var mount = pending.Files;
                var (source, translation) = Remount(mount, rescan: true);
                var current = translations.Sources.Find(localization.Language);
                var languageId = current is null ? localization.Language : translation.Sources.Find(current.Source, current.Name)?.Language
                    ?? throw new DirectoryNotFoundException(current.Directory);
                translation.Select(languageId);
                var choice = new SnapshotLocale(languageId, localization.FontOverride, localization.FontScale);
                var bank = PrepareBank(mount);
                var config = VmProjectLoader.Load(mount, encoding);
                bool inactive = FocusPolicy.PauseOnInactive(options, mount, encoding);
                var normal = OpenSaves(mount); vm.WriteExitStatus(normal);
                var nextWarnings = new List<string>(); var warn = ReportTo(nextWarnings);
                StartupPresentation intro = null!;
                next = CreateWorld(pending, source, translation, fresh =>
                {
                    fresh.Options.TraceInstructions = vm.Options.TraceInstructions;
                    intro = ColdStart(fresh, mount, translation, normal, config, warn, loadSlot: null);
                    if (intro.Playing)
                    {
                        // Start is delayed until the last slide. Validate and cache the entry before committing.
                        source.Load(config?.InitialScript.Text ?? "ゲームメイン.lsb");
                        fresh.Expressions.Resolve("@FullScr")!.Set(window.Fullscreen);
                    }
                }, config, bank, warn, detachOnFailure: true, choice);
                var inspector = new VariableInspector(next.Vm, consoleLocale) { Package = translation.Package };
                next.Renderer.BeginFrame();
                next.GameScene = intro.Scene ?? next.Presenter.Build(); next.Renderer.SetScene(next.GameScene);
                next.Renderer.Render(TimeSpan.Zero, drawToWindow: false); next.Renderer.EndFrame();

                masterAudio.FlushPendingSave(clock.ElapsedMilliseconds, force: true);
                bool wasComposing = world.Composing(window);
                input.Suspend();
                bool saved = BackupBeforeRestart(wasComposing);
                normal.Flush();
                var previous = Publish(next, inspector);
                project = config; midiBank = bank; startup = intro; pauseInactive = inactive;
                warnings = nextWarnings; resourceWarning = warn;
                width = renderer.LogicalWidth; height = renderer.LogicalHeight; window.SetLogicalSize(width, height);
                window.RestoreIme([], null); agentControl.ResetSession();
                lastFlip = null; historicalDisplay = false; restoreWindow = null;
                visiblePages = pageCount = 0; selections.Clear(); selectionCount = 0;
                titleTaken = false; nextClick = options.AutoClickAfterMs;
                lastClock = new(0, options.Speed, 0, false, options.SpeedMax);
                PresentReplacement(previous);
                var message = consoleLocale[saved ? UiText.RestartedWithSnapshot : UiText.Restarted];
                localization.ShowToast(message); return message;
            }
            catch (Exception e) when (e is not OutOfMemoryException && next != world)
            {
                next?.Discard();
                var message = consoleLocale.Format(UiText.RestartFailed, e.Message.TrimEnd('.', '。', '\r', '\n'));
                log.Write(LogLevel.Debug, LogSource.Player, e.ToString()); localization.ShowToast(message, error: true);
                throw new FormatException(message, e);
            }
            finally
            {
                playbackClock.Rebase(clock.ElapsedMilliseconds);
                output?.SetSuspended(Paused());
            }
        }
        if (options.ConfirmRestart is not null || options.AllowsDeveloperWindows && offscreenConsole is null)
        {
            debugger.RestartGame = Restart;
            if (options.AllowsDeveloperWindows) window.RestartGame = debugger.RequestRestart;
        }
        bool agentEnabled = agentControl.Settings.CliEnabled || agentControl.Settings.McpEnabled || agentControl.Settings.HttpEnabled;
        if (options.AllowsDeveloperWindows || agentEnabled)
        {
            if (agentEnabled) agentControl.Start();
            debugger.AttachAgentControl(agentControl, deferSession: !agentEnabled);
        }
        started?.Invoke();
        int presentCountdown = 3;
        for (int frame = 0; frame < options.Frames && !window.ShouldClose; frame++)
        {
            window.RefreshTheme();
            long frameStart = Stopwatch.GetTimestamp();
            var stages = perf is null ? null : new Dictionary<string, double>();
            long stageTick = frameStart;
            void Stage(string name) { long tick = Stopwatch.GetTimestamp(); if (stages is not null) stages[name] = Stopwatch.GetElapsedTime(stageTick, tick).TotalMilliseconds; stageTick = tick; }
            bool paused = Paused();
            output?.SetSuspended(paused);
            frameTime = options.VirtualTime ? (long)frame * options.FrameMs : clock.ElapsedMilliseconds;
            cacheLifetime.FrameMilliseconds = frameTime; // Real time continues while paused/minimized; virtual time is the frame clock itself.
            var frameScheduler = !options.VirtualTime && !paused && !startup.Playing ? playbackScheduler : null;
            long targetNow = frameScheduler is not null ? playbackClock.UpdateTarget(frameTime, paused) : 0;
            long now = options.VirtualTime ? virtualOffset + frameTime
                : frameScheduler is not null ? playbackClock.Now
                : startup.Playing ? playbackClock.UpdateSplash(frameTime, paused)
                : playbackClock.Update(frameTime, paused);
            bool limit = exitMs > 0 && now > exitMs || wallTimeout > 0 && totalClock.ElapsedMilliseconds >= wallTimeout;
            if (limit && scenario is null) break;
            startup.Advance(now);
            masterAudio.FlushPendingSave(clock.ElapsedMilliseconds);
            debugger.BetweenFrames();
            if (replaced)
            {
                replaced = false;
                presentCountdown = 3;
                var resumed = new GameFrame(vm, presenter, input, lastClock.Now) { GameTime = vm.Now, Window = window, Localization = localization, PresentCount = renderer.PresentCount };
                options.Presented?.Invoke(new(resumed, renderer, true));
                if (resumed.Stop) break;
                framePacer?.Wait();
                continue;
            }
            if (tuning is not null) tuning.WindowMinimized(tuning.MinimizedCap && Raylib.IsWindowMinimized());
            renderer.BeginFrame();
            var actual = window.ReadInput();
#if MAC_TOOLS
            if (options.AllowsDeveloperWindows && (actual.PressedKeys.Contains((int)KeyboardKey.F3) || actual.DownKeys.Contains((int)KeyboardKey.F3) || actual.ReleasedKeys.Contains((int)KeyboardKey.F3)))
            {
                if (actual.PressedKeys.Contains((int)KeyboardKey.F3)) debugger.Toggle();
                actual = actual with { PressedKeys = Without(actual.PressedKeys, KeyboardKey.F3), DownKeys = Without(actual.DownKeys, KeyboardKey.F3), ReleasedKeys = Without(actual.ReleasedKeys, KeyboardKey.F3) };
            }
#endif
            if (options.AllowsDeveloperWindows && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) && Raylib.IsFileDropped())
                HandleDrop(Raylib.GetDroppedFiles(), localization, path => GameOpening.Confirm(window.Handle, Path.GetFileName(path), consoleLocale), OpenGame, pack =>
                {
                    try
                    {
                        string id = files.MountAssetPack(pack);
                        fontSettings?.RememberAssetPacks(files.AssetPacks.Select(p => p.Directory));
                        localization.Notify(consoleLocale.Format(UiText.AssetsAdded, id));
                    }
                    catch (Exception e)
                    {
                        log.Write(LogLevel.Warn, LogSource.Resource, e.Message);
                        localization.Notify(consoleLocale.Format(UiText.Failure, e.Message.Split(['\r', '\n'], 2)[0]), error: true);
                    }
                });
            if (actual.PressedKeys.Contains((int)KeyboardKey.F12) && !localization.DialogOpen)
            {
                try { screenshots.Save(null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { localization.Notify(consoleLocale.Format(UiText.Failure, e.Message), true); }
            }
            if (actual.PressedKeys.Contains((int)KeyboardKey.F12) || actual.DownKeys.Contains((int)KeyboardKey.F12) || actual.ReleasedKeys.Contains((int)KeyboardKey.F12))
                actual = actual with { PressedKeys = Without(actual.PressedKeys, KeyboardKey.F12), DownKeys = Without(actual.DownKeys, KeyboardKey.F12), ReleasedKeys = Without(actual.ReleasedKeys, KeyboardKey.F12) };
            if (perfTitle is not null) actual = perfTitle.FilterInput(actual);
            bool wasFullscreen = window.Fullscreen;
            actual = window.FilterRestartShortcut(actual, options.AllowsDeveloperWindows && !localization.DialogOpen && !localization.ChoosingPath && !localization.BlocksGameInput).Input;
            actual = localization.ChoosingPath ? window.FilterMuteShortcut(actual, allowMute: false).Input
                : window.ApplyShortcuts(actual, allowMute: !localization.BlocksGameInput);
            if (wasFullscreen != window.Fullscreen) vm.Expressions.Resolve("@FullScr")!.Set(window.Fullscreen);
            void RouteInput(PlayerInput snapshot)
            {
                var filtered = localization.Update(snapshot, now);
                if (localization.BlocksGameInput) input.Suspend();
                else if (startup.Playing) startup.Input(filtered);
                else input.Apply(filtered, startup.GameTime);
            }
            if (scenario is null)
            {
                if (options.FrameDriver is null && !paused) RouteInput(actual);
                else localization.Update(LocalizationOverlay.EmptyInput, now);
            }
            var scripted = new GameFrame(vm, presenter, input, now)
            {
                GameTime = startup.GameTime, Window = window, Localization = localization, InputRouter = RouteInput, PresentCount = renderer.PresentCount,
                IsInputBlocked = () => localization.BlocksGameInput || startup.Playing
            };
            lastFrame = scripted;
            agentControl.Drain(scripted, renderer);
            options.FrameObserver?.Invoke(scripted);
            if (scenarioHost is not null)
            {
                scenarioHost.SetFrame(scripted);
                if (limit) scenario!.Fail(scenarioHost, "Application timeout."); else scenario!.Update(scenarioHost);
                scenarioHost.FlushInput();
                scripted.Stop = scenario.Finished;
            }
            options.FrameDriver?.Invoke(scripted);
            if (localization.BlocksGameInput) input.Suspend();
            if (options.AutoClick && !localization.BlocksGameInput && now >= nextClick)
            { if (startup.Playing) startup.Skip(); else input.AutoClick(); nextClick = now + options.ClickMs; }
            if (restoreWindow != (window.FramebufferWidth, window.FramebufferHeight))
            { restoreWindow = null; renderer.Resize(window.FramebufferWidth, window.FramebufferHeight); }
            text.OutputScale = renderer.Viewport.Scale;
            Stage("input");
            bool stationary = false;
            PresentationList currentScene;
            using (var frameReads = media.BeginBuild())
            {
                if (!paused && !startup.Playing)
                {
                    var reads = frameReads.For(vm.Files);
                    if (frameScheduler is not null)
                    {
                        stationary = frameScheduler.Update(vm, targetNow, startup.GameTime - now, frameStart, reads);
                        now = playbackClock.Now;
                        startup.Advance(now);
                    }
                    else { vm.Update(startup.GameTime, null, reads); perfTitle?.VmUpdated(); }
                }
                Stage("vm");
                if (!startup.Playing) window.SetFullscreen(vm.Expressions.Resolve("@FullScr")!.Value.AsBool());
                currentScene = startup.Scene ?? presenter.Build(); // input hits belong to the restored live objects
            }
            bool firstGameFrame = !presented && !startup.Playing;
            presented = false;
            var gameScene = beforeLoad ?? currentScene; historicalDisplay = beforeLoad is not null;
            if (snapshotLayers) { world.GameScene = gameScene; world.HistoricalSummary = null; }
            var scene = localization.Compose(gameScene, presenter); bool overlayDrawn = !ReferenceEquals(scene, gameScene);
            string cursorSource = localization.BlocksGameInput ? "" : presenter.Hover?.Owner.Get(PropertyType.PR_CURSOR).AsString() ?? "";
            if (cursorSource.Length == 0) cursorSource = vm.Expressions.Resolve("@Cursor")!.Value.AsString();
            window.SetCursorSource(cursorSource, path => files.ReadAllBytes(path), resourceWarning);
            if (!localization.BlocksGameInput && presenter.EditCaret is { } caret) window.SetTextCaret(caret.Position, caret.Height);
            window.SetTextInput(localization.BlocksGameInput ? null : vm.FocusedControl);
            if (beforeLoad is null && vm.Flip is { } flip && !ReferenceEquals(flip, lastFlip))
            {
                var transition = new TransitionSettings((FlipEffect)flip.Wipe, flip.Reverse, flip.Parameter0, flip.Parameter1, flip.DifferenceOnly,
                    flip.Wipe is >= 19 and <= 21 && flip.Source.Length > 0 ? media.TransitionMask(flip.Source) : null);
                if (snapshotLayers) renderer.SetGameLayer(gameScene, overlayDrawn, transition, TimeSpan.FromMilliseconds(flip.DurationMs), TimeSpan.FromMilliseconds(flip.StartMs), beforeFlip);
                renderer.TransitionTo(scene, transition, TimeSpan.FromMilliseconds(flip.DurationMs), TimeSpan.FromMilliseconds(flip.StartMs), beforeFlip); lastFlip = flip;
            }
            else { if (snapshotLayers) renderer.SetGameLayer(gameScene, overlayDrawn, null, default, default, null); renderer.SetScene(scene); }
            beforeFlip = beforeLoad = null;
            Stage("scene");
            bool ended = options.ExitAfterPages > 0 && pageCount >= options.ExitAfterPages || vm.State is VmState.Faulted or VmState.Terminated or VmState.Completed || frame + 1 == options.Frames;
            if (ended && scenario is { Finished: false }) scenario.Fail(scenarioHost!, $"Player ended in {vm.State} before scenario completion.");
            bool titleReady = scenario is null && !titleTaken && presenter.ConfirmTarget() is { MenuIndex: >= 0 } && (vm.Flip?.Progress(startup.GameTime) ?? 1) >= 1;
            // Scripted runs can update without swapping every frame. Captures always render the current scene.
            if (scenario is null || frame % 4 == 0 || scripted.CaptureName is not null || scripted.Stop ||
                captureTimes.TryPeek(out var due) && now >= due)
            {
                renderer.Render(TimeSpan.FromMilliseconds(startup.GameTime), drawToWindow: false);
                // Keep swapping long enough to refresh all buffers after damage. Poll exactly once on
                // either path: EndDrawing already does it. Non-Windows backends also pace in EndDrawing.
                bool repaint = window.TakeRepaintRequested();
                if (renderer.LastRenderUpdatedFinal || repaint || firstGameFrame || renderer.CapturedThisFrame ||
                    scripted.CaptureName is not null || pages.Count != 0 || titleReady && capturePages)
                    presentCountdown = 3;
                if (presentCountdown > 0 || !CanSkipPresent(options, framePacer?.TargetFps ?? 0))
                {
                    renderer.Present();
                    if (presentCountdown > 0) presentCountdown--;
                }
                else Raylib.PollInputEvents();
                if (snapshotLayers) renderer.RenderGameLayer(TimeSpan.FromMilliseconds(startup.GameTime), overlayDrawn);
                presented = !startup.Playing; lastClock = playbackClock.Capture(now);
                if (ShouldShowStartupShortcutHint(options, presented, startupHintShown, localization.HasActiveToast, localization.Visible,
                    localization.DialogOpen, localization.ChoosingPath, offscreenConsole))
                {
                    localization.Notify(consoleLocale[UiText.StartupShortcutHint]); startupHintShown = true;
                }
                recording?.Presented();
                if (tuning is { } observed)
                {
                    observed.ObserveSpeed(now, clock.ElapsedMilliseconds, paused, startup.Playing, stationary);
                    perfTitle?.SetActualSpeed(observed.ActualSpeed, observed.SpeedStationary);
                }
                if (perfTitle is null) window.Caption.Refresh(); else perfTitle.Presented(vm.Project?.ProjectName.Text, renderer.Viewport.Scale);
            }
            Stage("render-and-present");
            if (titleReady)
            {
                if (options.ScreenshotDirectory is not null || options.ExitAfterPages > 0) Save("title", "title.png", "");
                titleTaken = true;
                perf?.Startup("title-first-frame-total", totalClock.Elapsed.TotalMilliseconds);
            }
            while (pages.TryDequeue(out var page))
            {
                pageCount++; Save("page", $"page-{pageCount:D3}.png", page.Entry.Detail, page.Scene, page.Controls);
            }
            while (captureTimes.TryPeek(out var captureTime) && now >= captureTime)
            { captureTimes.Dequeue(); Save("timeline", $"timeline-{captureTime:D6}.png", ""); }
            if (scripted.CaptureName is { } captureName) Save("script", Path.GetFileName(captureName) + ".png", "");
            Stage("captures");
            SceneResources.TrimIfNeeded(frame, vm.Scene, media, renderer, audio);
            Stage("cache-maintenance");
            renderer.EndFrame();
            agentControl.AfterFrame();
            if (presented) options.Presented?.Invoke(new(scripted, renderer, false));
            framePacer?.Wait();
            perf?.Frame(Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds, now, stages!);
            perf?.Sample(now, vm.InstructionCount, visiblePages, vm.Location?.ToString(), CacheStats);
            recording?.Update(consoleLocale, log);
            if (scripted.Stop) break;
            if (ended || options.ExitAfterPages > 0 && pageCount >= options.ExitAfterPages) break;

            void Save(string kind, string filename, string value, PresentationList? snapshot = null, IReadOnlyList<ScenarioControl>? controls = null)
            {
                string path = options.ScreenshotDirectory is null ? "" : Path.GetFullPath(Path.Combine(options.ScreenshotDirectory, filename));
                var capturedScene = snapshot ?? scene;
                var image = snapshot is null ? renderer.Capture() : renderer.CaptureScene(snapshot);
                var withoutText = renderer.CaptureScene(capturedScene with { Items = capturedScene.Items.Where(i => i is not TextItem).ToArray() });
                int textPixels = 0;
                for (int p = 0; p < image.Pixels.Length; p += 4)
                    if (!image.Pixels.AsSpan(p, 3).SequenceEqual(withoutText.Pixels.AsSpan(p, 3))) textPixels++;
                if (path.Length > 0)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var stream = File.Create(path); StandardImageCodec.WritePng(image, stream);
                }
                captures.Add(new(kind, path, now, value, capturedScene.Items.OfType<TextItem>().Sum(t => t.Layout.RevealCount), textPixels)
                    { Controls = controls ?? GameScenarioHost.CaptureControls(vm) });
            }
        }
        masterAudio.FlushPendingSave(clock.ElapsedMilliseconds, force: true);
        if (scenario is { Finished: false } && lastFrame is not null)
        {
            scenario.Fail(scenarioHost!, "Window closed before scenario completion.");
            string failurePath = Path.Combine(options.ScreenshotDirectory!, "failure.png");
            Directory.CreateDirectory(options.ScreenshotDirectory!); renderer.SavePng(failurePath);
            captures.Add(new("script", failurePath, vm.Now, "", 0, 0));
        }
        warnings.AddRange(localization.Warnings);
        recording?.Update(consoleLocale, log, finish: true);
        perf?.Sample(vm.Now, vm.InstructionCount, visiblePages, vm.Location?.ToString(), CacheStats, final: true);
        warnings.AddRange(translations.Report.Diagnostics.Select(w => w.ToString()));
        var result = new GameRunResult(vm.State, vm.Now, vm.InstructionCount, width, height, captures, selections, vm.Diagnostics.Errors.Select(e => e.Detail).ToArray(),
            warnings.Concat(vm.Diagnostics.Unimplemented.Select(i => i.Kind + ":" + i.Name)).Distinct(StringComparer.Ordinal).ToArray())
        {
            Scenario = scenario?.Report(lastFrame?.Now ?? vm.Now), StartupMs = startupMs, WallMs = totalClock.Elapsed.TotalMilliseconds, Splash = startup.Report,
            Title = window.Title, Cursor = window.CursorSource, LoadedCursors = window.LoadedCursors, Fullscreen = window.Fullscreen, DpiScale = window.Dpi.X,
            LocalizationChanges = localization.Changes,
            ResourceNotices = vm.Diagnostics.ResourceNotices.ToArray(),
            Warnings = vm.Diagnostics.Warnings.Select(e => e.Detail).ToArray(),
            SelectionCount = selectionCount,
            Coverage = vm.Coverage?.Report(VfsScriptSource.EnumeratePaths(files).Select(p => (p, scripts.Load(p))),
                vm.Expressions.Evaluator.TextCacheHits, vm.Expressions.Evaluator.TextParseCount)
        };
        if (options.Report is not null) PlayerReports.Write(options.Report, result);
        recent?.Finished(options.Game, translations.Package?.Manifest.DisplayName);
        if (Environment.UserInteractive && options.AllowsFaultDialog && !offscreen &&
            vm.State == VmState.Faulted && vm.Diagnostics.Errors.LastOrDefault() is { } fault)
        {
            if (OperatingSystem.IsWindows()) NativeSystemDialogs.ScriptError(window.Handle, FormatScriptFault(fault, log.FilePath));
            else if (OperatingSystem.IsMacOS()) MacDialogs.Alert("LiveMaker Player — Script error", FormatScriptFault(fault, log.FilePath));
        }
        return result;

        static int[] Without(IReadOnlyList<int> keys, KeyboardKey key) => keys.Where(k => k != (int)key).ToArray();
    }

    internal static bool CanSkipPresent(GameOptions options, int targetFps) => targetFps > 0 && !options.VirtualTime &&
        options.Scenario is null && options.Presented is null && options.ScreenshotDirectory is null && options.CaptureTimesMs.Count == 0;

    internal static void HandleDrop(string[] paths, LocalizationOverlay overlay, Func<string, bool> confirm, Action<string> open, Action<string>? addAssetPack = null)
    {
        if (paths.Length == 0 || overlay.DialogOpen) return;
        var path = paths[0]; var ui = overlay.PickerLocale;
        try
        {
            if (Directory.Exists(path) && TranslationSources.Identify(path).Packages.Length > 0) overlay.TryAddTranslation(path);
            else if (Directory.Exists(path) && IsMediaPack(path) && addAssetPack is not null) addAssetPack(path);
            else if (GameOpening.GameExtension(path) && File.Exists(path) || Directory.Exists(path) && IsGameDirectory()) { if (confirm(path)) open(path); }
            else overlay.Notify(ui.Format(UiText.PathBadDrop, Path.GetFileName(Path.TrimEndingDirectorySeparator(path))), true);
        }
        catch (Exception e) { overlay.Notify(e is FormatException ? e.Message : ui.Format(UiText.Failure, e.Message), true); }
        if (paths.Length > 1) overlay.Notify(ui[UiText.PathOneDrop]);
        bool IsGameDirectory() { try { GameOpening.Probe(path); return true; } catch (Exception) { return false; } }
        static bool IsMediaPack(string root)
        {
            if (File.Exists(Path.Combine(root, "assets.json"))) return true;
            string files = Directory.Exists(Path.Combine(root, "files")) ? Path.Combine(root, "files") : root;
            return Directory.EnumerateFiles(files, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Any(p => LiveMaker.Core.Archive.MediaOverrideIndex.Category(Path.GetExtension(p)) is not null);
        }
    }

    internal static bool ShouldShowStartupShortcutHint(GameOptions options, bool presented, bool alreadyShown, bool hasActiveToast,
        bool panelOpen, bool dialogOpen, bool choosingPath, DebugCommandQueue? offscreenConsole) =>
        presented && options.AllowsDeveloperWindows && !options.Hidden && options.Scenario is null && !options.VirtualTime && !options.DebugConsole &&
        offscreenConsole is null && !alreadyShown && !hasActiveToast && !panelOpen && !dialogOpen && !choosingPath;

    internal static string FormatScriptFault(VmTraceEntry fault, string? logPath) =>
        "游戏脚本遇到错误，无法继续。 / The game stopped because of a script error.\n\n" +
        $"脚本位置 / Script: {fault.Location?.ToString() ?? "未知 / unknown"}\n" +
        $"错误 / Error: {fault.Detail}\n" +
        $"日志 / Log: {logPath ?? "未写入文件 / no log file"}\n\n" +
        "点击确定关闭播放器。 / Select OK to close the player.";
}
