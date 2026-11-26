using System.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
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
    internal static GameRunResult Execute(GameOptions options, PlayerLog? log, Action? started, DebugCommandQueue? offscreenConsole = null)
    {
        PlayerCommandLine.Validate(options);
        log ??= new PlayerLog(stdout: Console.Out, stderr: Console.Error);
        var consoleLocale = ConsoleLocale.Create(options.ConsoleLanguage);
        var saveDirectory = options.SaveDirectory ?? PlayerDataPaths.SaveDirectory(options.Game);
        void FontWarning(string message) => log.Write(LogLevel.Warn, LogSource.Resource, message);
        var fontSettings = PlayerFontSettings.ForGame(options, saveDirectory, FontWarning, message => log.Write(LogLevel.Info, LogSource.Resource, message), consoleLocale);
        var settings = new PerformanceSettings(options, saveDirectory, fontSettings, s => log.Write(LogLevel.Warn, LogSource.Player, s), s => log.Write(LogLevel.Info, LogSource.Player, s), locale: consoleLocale);
        log.FileMinimum = settings.FileLevel.Value;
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
        using var files = GameFileSystem.Open(options.Game, saveDirectory: saveDirectory, encoding: encoding.GameEncoding, translationsDirectory: options.TranslationsDirectory);
        var scripts = new VfsScriptSource(files, encoding, deferText: true);
        var translations = new TranslationSession(files, scripts, encoding);
        string? language = fontSettings is null ? options.Language : fontSettings.Restore(translations, options.Language);
        translations.Select(language == "original" ? null : language);
        var midiBank = MidiBank.ForGame(new(options.MidiBank, options.SoundFont, AppContext.BaseDirectory, files.GameDirectory), files,
            line => log.Write(LogLevel.Info, LogSource.Audio, line), warning => log.Write(LogLevel.Warn, LogSource.Audio, warning));
        var project = VmProjectLoader.Load(files, encoding);
        Startup("vfs-project-translations");
        var warnings = new List<string>();
        void ResourceWarning(string warning) { warnings.Add(warning); log.Write(LogLevel.Warn, LogSource.Resource, warning); }
        int width = project?.Width ?? 800, height = project?.Height ?? 600;
        bool explicitSize = options.Width > 0 || options.Height > 0;
        var initialSize = WindowSizing.Size(width, height, !explicitSize && settings.Scale.Source == UiText.PsSaved ? WindowSizing.FitSaved(width, height, settings.Scale.Value) : settings.Scale.Value);
        var consoleShortcut = Win32ConsoleShortcut.ForGame(options);
        using var window = new PlayerWindow(width, height, options.Width > 0 ? options.Width : initialSize.Width, options.Height > 0 ? options.Height : initialSize.Height,
            options.Hidden || offscreenConsole is not null, project?.ProjectName.Text, consoleShortcut, () => translations.Package?.Manifest.WindowTitle);
        window.RestoreSize(options, settings.Scale, initial: true);
        if (options.AllowsDeveloperWindows) window.ScaleSelected = settings.RememberScale;
        window.SetFullscreen(options.Fullscreen);
        bool pauseInactive = FocusPolicy.PauseOnInactive(options, files, encoding);
        Startup("window");
        var fontCatalog = SystemFontCatalog.ScanSystem(Path.Combine(options.FontCacheDirectory ?? Path.Combine(saveDirectory, "cache"), "fonts-v2.json"));
        foreach (var message in fontCatalog.Diagnostics) log.Write(LogLevel.Debug, LogSource.Resource, message);
        Startup("font-catalog");
        using var fonts = new FontProvider(fontCatalog, translations.Package?.Manifest.Fonts);
        fonts.LoadPixelFonts(files, encoding.GameEncoding, ResourceWarning);
        var cacheLifetime = new CacheLifetime { FrameMilliseconds = 0, IdleSeconds = settings.IdleSeconds.Value };
        using var renderer = new PresentationRenderer(width, height, window.FramebufferWidth, window.FramebufferHeight, fonts, cacheLifetime)
            { TextureBudgetBytes = settings.Texture.Value, FontAtlasBudgetBytes = settings.Atlas.Value };
        var media = new GameMediaCache(files, encoding.GameEncoding, settings.Image.Value, cacheLifetime);
        media.ImageInvalidated = renderer.Invalidate;
        var text = new VmTextMeasurer(fonts, media, options.Font ?? translations.Package?.Manifest.Fonts.FirstOrDefault()) { OutputScale = renderer.Viewport.Scale };
        var backend = new LiveMaker.Media.Video.FfmpegBackend(diagnostic: message => log.Write(LogLevel.Warn, LogSource.Media, message));
        using var audio = new MixerAudioHost(new AudioMixer(), options.VirtualTime || options.NoAudio, midiBank, settings.Audio.Value, backend, cacheLifetime);
        using var video = new LiveMaker.Media.Video.FfmpegVideoHost(backend, audio)
        {
            ImageInvalidated = renderer.Invalidate, DebugDiagnostic = message => log.Write(LogLevel.Debug, LogSource.Media, message)
        };
        using var output = audio.VirtualClock ? null : new RaylibAudioOutput(audio.Mixer);
        if (perf is not null) { media.Operation = perf.Operation; audio.Operation = perf.Operation; fonts.Operation = perf.Operation; renderer.Operation = perf.Operation; }
        Startup("renderer-audio");
        var capture = new RendererScreenCapture { Renderer = renderer };
        var system = new PlayerSystemHost(files, saveDirectory, encoding, window, capture,
            interactive: !options.Hidden && !options.VirtualTime && options.Scenario is null);
        var vmOptions = new VmOptions { CollectCoverage = options.CollectCoverage, CalendarClock = options.IsInteractive ? TimeProvider.System : null };
        using var vm = new LmVm(scripts, vmOptions, encoding: encoding, textMeasurer: text, audio: audio, screenCapture: capture, system: system, video: video) { Files = files };
        // Subscribe before AttachSaves/LoadGame: an invalid STATUS or slot supplement reports here.
        vm.Diagnostics.Trace += entry =>
        {
            if (entry.Kind is not ("dispatch" or "batch") || vm.Options.TraceInstructions) log.VmEntry(entry);
        };
        vm.AttachSaves(new(encoding, saveDirectory, files.GameDirectory));
        if (project is not null) vm.LoadProject(project);
        var startup = StartupPresentation.Create(options.NoSplash ? null : translations.Package?.Manifest.Splash, width, height, files, encoding.GameEncoding, ResourceWarning, () =>
        {
            vm.Start(project?.InitialScript.Text ?? "ゲームメイン.lsb");
            if (options.LoadSlot is { } slot && !vm.LoadGame(slot)) throw new InvalidDataException($"Save slot {slot} is unavailable.");
            vm.Expressions.Resolve("@FullScr")!.Set(window.Fullscreen);
            if (options.LoadSlot is not null) translations.RefreshAfterLoad(vm);
        });
        var presenter = new ScenePresenter(vm, media, text, fonts); capture.Presenter = presenter;
        PresentationList? beforeFlip = null, beforeLoad = null;
        // A load callback can create and discard its own screenshot within one VM update.
        // Ordinary flips start with what the player actually saw, including the last menu animation frame.
        vm.BeforeAnimatedFlip += () => beforeFlip = vm.InAfterLoadCallback ? presenter.Build(updateHits: false, retainMovieFrames: true) : null;
        vm.BeforeDeferredLoad += () => beforeLoad = presenter.Build(updateHits: false, retainMovieFrames: true);
        var input = new SceneInput(vm, presenter) { ReadClipboard = Raylib.GetClipboardText_, WriteClipboard = Raylib.SetClipboardText };
        GameDebugger? debugHost = null;
        var dialogs = new DialogSlot();
        using var paths = OperatingSystem.IsWindows() && options.AllowsDeveloperWindows ? new Win32PathDialogs(window.Handle, dialogs) : null;
        using var localization = new LocalizationOverlay(translations, files, vm, fonts, text, fontCatalog, options.Font, options.LocalizationActions,
            FontWarning, fontSettings, OperatingSystem.IsWindows() && options.AllowsDeveloperWindows ? Win32FontDialog.ForWindow(window.Handle) :
#if MAC_TOOLS
                OperatingSystem.IsMacOS() && options.AllowsDeveloperWindows ? events => new MacFontDialog(events, () => debugHost?.Toggle()) :
#endif
                null, options.FontScale)
            { PickerLocale = consoleLocale, Dialogs = dialogs, PathDialogs = paths,
                ChooseTranslation = OperatingSystem.IsMacOS() && options.AllowsDeveloperWindows ? MacDialogs.ChooseTranslation : null,
                ShowToasts = options.AllowsDeveloperWindows || options.ForceToasts, FeedbackTime = options.FeedbackTime,
                ScenarioPanelV1 = scenarioDocument?.Version == 1,
                FeedbackLog = (s, error) => log.Write(error ? LogLevel.Warn : LogLevel.Info, LogSource.Console, s) };
        media.Diagnostic = vm.ReportMissingResource;
        var pages = new Queue<(VmTraceEntry Entry, PresentationList Scene, IReadOnlyList<ScenarioControl> Controls)>();
        int visiblePages = 0;
        bool capturePages = scenario is not null ? scenarioDocument?.CapturePages == true : options.ScreenshotDirectory is not null || options.ExitAfterPages > 0;
        var selections = new List<string>();
        long selectionCount = 0;
        vm.Diagnostics.Trace += entry =>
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
        };
        var captures = new List<GameCapture>();
        var clock = Stopwatch.StartNew(); long nextClick = options.AutoClickAfterMs; bool titleTaken = false, timedTaken = false; int pageCount = 0;
        var playbackClock = new PlaybackClock();
        var captureTimes = new Queue<long>(options.CaptureTimesMs.Order());
        FlipState? lastFlip = null;
        Raylib.SetTargetFPS(options.VirtualTime ? 0 : settings.FrameCap.Value);
        renderer.Render(TimeSpan.Zero);
        Startup("vm-initialization-blank-frame");
        double startupMs = totalClock.Elapsed.TotalMilliseconds;
        GameFrame? lastFrame = null;
        var perfTitle = PerformanceTitle.Create(options, window.Caption, () => new(vm.Project?.ProjectName.Text, vm.InstructionCount, vm.State, vm.Location),
            fontStorage: () => fonts.StorageStatistics);
        var recent = options.AllowsDeveloperWindows ? new RecentGames(s => log.Write(LogLevel.Warn, LogSource.Player, s)) : null;
        recent?.Started(options.Game, project?.ProjectName.Text, translations.Package?.Manifest.DisplayName, DateTimeOffset.Now);
        var screenshots = new GameScreenshots(saveDirectory, renderer.SavePng, name => localization.Notify(consoleLocale.Format(UiText.Shot, name)));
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
        if (perfTitle is not null)
        {
            tuning = new(playbackClock, Raylib.SetTargetFPS, enabled =>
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
            controls = new(window, perfTitle, localization, vm, tuning, saveDirectory, pathCommands, recent?.Read() ?? [], commands);
        }
        using var debugger = debugHost = new GameDebugger(options, vm, log, consoleShortcut, controls, rayLog, consoleLocale, dialogs, pathCommands, settings, offscreenConsole) { InspectorTranslations = translations };
        started?.Invoke();
        for (int frame = 0; frame < options.Frames && !window.ShouldClose; frame++)
        {
            long frameStart = Stopwatch.GetTimestamp();
            var stages = perf is null ? null : new Dictionary<string, double>();
            long stageTick = frameStart;
            void Stage(string name) { long tick = Stopwatch.GetTimestamp(); if (stages is not null) stages[name] = Stopwatch.GetElapsedTime(stageTick, tick).TotalMilliseconds; stageTick = tick; }
            bool paused = pauseInactive && !window.Focused && !localization.ChoosingPath;
            output?.SetSuspended(paused);
            long frameTime = options.VirtualTime ? (long)frame * options.FrameMs : clock.ElapsedMilliseconds;
            cacheLifetime.FrameMilliseconds = frameTime; // Real time continues while paused/minimized; virtual time is the frame clock itself.
            long now = options.VirtualTime ? frameTime : playbackClock.Update(frameTime, paused);
            bool limit = exitMs > 0 && now > exitMs || wallTimeout > 0 && totalClock.ElapsedMilliseconds >= wallTimeout;
            if (limit && scenario is null) break;
            startup.Advance(now);
            debugger.BetweenFrames();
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
                HandleDrop(Raylib.GetDroppedFiles(), localization, path => GameOpening.Confirm(window.Handle, Path.GetFileName(path), consoleLocale), OpenGame);
            if (actual.PressedKeys.Contains((int)KeyboardKey.F12) && !localization.DialogOpen)
            {
                try { screenshots.Save(null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { localization.Notify(consoleLocale.Format(UiText.Failure, e.Message), true); }
            }
            if (actual.PressedKeys.Contains((int)KeyboardKey.F12) || actual.DownKeys.Contains((int)KeyboardKey.F12) || actual.ReleasedKeys.Contains((int)KeyboardKey.F12))
                actual = actual with { PressedKeys = Without(actual.PressedKeys, KeyboardKey.F12), DownKeys = Without(actual.DownKeys, KeyboardKey.F12), ReleasedKeys = Without(actual.ReleasedKeys, KeyboardKey.F12) };
            if (perfTitle is not null) actual = perfTitle.FilterInput(actual);
            bool wasFullscreen = window.Fullscreen;
            if (!localization.ChoosingPath) actual = window.ApplyShortcuts(actual);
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
                GameTime = startup.GameTime, Window = window, Localization = localization, InputRouter = RouteInput,
                IsInputBlocked = () => localization.BlocksGameInput || startup.Playing
            };
            lastFrame = scripted;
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
            renderer.Resize(window.FramebufferWidth, window.FramebufferHeight); text.OutputScale = renderer.Viewport.Scale;
            Stage("input");
            if (!paused && !startup.Playing) { vm.Update(startup.GameTime); perfTitle?.VmUpdated(); }
            Stage("vm");
            if (!startup.Playing) window.SetFullscreen(vm.Expressions.Resolve("@FullScr")!.Value.AsBool());
            var currentScene = startup.Scene ?? presenter.Build(); // input hits belong to the restored live objects
            var scene = localization.Compose(beforeLoad ?? currentScene, presenter);
            string cursorSource = localization.BlocksGameInput ? "" : presenter.Hover?.Owner.Get(PropertyType.PR_CURSOR).AsString() ?? "";
            if (cursorSource.Length == 0) cursorSource = vm.Expressions.Resolve("@Cursor")!.Value.AsString();
            window.SetCursorSource(cursorSource, path => files.ReadAllBytes(path), ResourceWarning);
            if (!localization.BlocksGameInput && presenter.EditCaret is { } caret) window.SetTextCaret(caret.Position, caret.Height);
            window.SetTextInput(localization.BlocksGameInput ? null : vm.FocusedControl);
            if (beforeLoad is null && vm.Flip is { } flip && !ReferenceEquals(flip, lastFlip))
            {
                var transition = new TransitionSettings((FlipEffect)flip.Wipe, flip.Reverse, flip.Parameter0, flip.Parameter1, flip.DifferenceOnly,
                    flip.Wipe is >= 19 and <= 21 && flip.Source.Length > 0 ? media.TransitionMask(flip.Source) : null);
                renderer.TransitionTo(scene, transition, TimeSpan.FromMilliseconds(flip.DurationMs), TimeSpan.FromMilliseconds(flip.StartMs), beforeFlip); lastFlip = flip;
            }
            else renderer.SetScene(scene);
            beforeFlip = beforeLoad = null;
            Stage("scene");
            bool ended = options.ExitAfterPages > 0 && pageCount >= options.ExitAfterPages || vm.State is VmState.Faulted or VmState.Terminated or VmState.Completed || frame + 1 == options.Frames;
            if (ended && scenario is { Finished: false }) scenario.Fail(scenarioHost!, $"Player ended in {vm.State} before scenario completion.");
            // Scripted runs can update without swapping every frame. Captures always render the current scene.
            if (scenario is null || frame % 4 == 0 || scripted.CaptureName is not null || scripted.Stop ||
                captureTimes.TryPeek(out var due) && now >= due || options.ScreenshotMs is { } shot && now >= shot)
            {
                renderer.Render(TimeSpan.FromMilliseconds(startup.GameTime));
                recording?.Presented();
                if (perfTitle is null) window.Caption.Refresh(); else perfTitle.Presented(vm.Project?.ProjectName.Text, renderer.Viewport.Scale);
            }
            Stage("render-and-present");
            if (scenario is null && !titleTaken && presenter.ConfirmTarget() is { MenuIndex: >= 0 } && (vm.Flip?.Progress(startup.GameTime) ?? 1) >= 1)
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
            if (!timedTaken && options.ScreenshotMs is { } when && now >= when)
            { Save("time", $"time-{when}.png", ""); timedTaken = true; if (options.ExitAfterPages == 0) break; }
            if (scripted.CaptureName is { } captureName) Save("script", Path.GetFileName(captureName) + ".png", "");
            Stage("captures");
            SceneResources.TrimIfNeeded(frame, vm.Scene, media, renderer, audio);
            Stage("cache-maintenance");
            renderer.EndFrame();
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
        if (Environment.UserInteractive && options.AllowsFaultDialog && offscreenConsole is null &&
            vm.State == VmState.Faulted && vm.Diagnostics.Errors.LastOrDefault() is { } fault)
        {
            if (OperatingSystem.IsWindows()) NativeSystemDialogs.ScriptError(window.Handle, FormatScriptFault(fault, log.FilePath));
            else if (OperatingSystem.IsMacOS()) MacDialogs.Alert("LiveMaker Player — Script error", FormatScriptFault(fault, log.FilePath));
        }
        return result;

        static int[] Without(IReadOnlyList<int> keys, KeyboardKey key) => keys.Where(k => k != (int)key).ToArray();
    }

    internal static void HandleDrop(string[] paths, LocalizationOverlay overlay, Func<string, bool> confirm, Action<string> open)
    {
        if (paths.Length == 0 || overlay.DialogOpen) return;
        var path = paths[0]; var ui = overlay.PickerLocale;
        try
        {
            if (Directory.Exists(path) && TranslationSources.Identify(path).Packages.Length > 0) overlay.TryAddTranslation(path);
            else if (GameOpening.GameExtension(path) && File.Exists(path) || Directory.Exists(path) && IsGameDirectory()) { if (confirm(path)) open(path); }
            else overlay.Notify(ui.Format(UiText.PathBadDrop, Path.GetFileName(Path.TrimEndingDirectorySeparator(path))), true);
        }
        catch (Exception e) { overlay.Notify(e is FormatException ? e.Message : ui.Format(UiText.Failure, e.Message), true); }
        if (paths.Length > 1) overlay.Notify(ui[UiText.PathOneDrop]);
        bool IsGameDirectory() { try { GameOpening.Probe(path); return true; } catch (Exception) { return false; } }
    }

    internal static string FormatScriptFault(VmTraceEntry fault, string? logPath) =>
        "游戏脚本遇到错误，无法继续。 / The game stopped because of a script error.\n\n" +
        $"脚本位置 / Script: {fault.Location?.ToString() ?? "未知 / unknown"}\n" +
        $"错误 / Error: {fault.Detail}\n" +
        $"日志 / Log: {logPath ?? "未写入文件 / no log file"}\n\n" +
        "点击确定关闭播放器。 / Select OK to close the player.";
}
