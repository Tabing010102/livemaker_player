using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Media.Text;
using LiveMaker.Media.Video;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Input;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Shell;
using LiveMaker.Player.Snapshots;
using Raylib_cs;

namespace LiveMaker.Player;

// Covers startup failures before the world takes ownership, without pinning the first VFS until exit.
internal sealed class PendingMount(GameFileSystem files) : IDisposable
{
    private GameFileSystem? pending = files;
    internal GameFileSystem Files => pending ?? throw new InvalidOperationException("Mount already transferred.");
    internal GameFileSystem Take() { var result = Files; pending = null; return result; }
    public void Dispose() => pending?.Dispose();
}

internal sealed class GameWorldOwner(GameWorld initial) : IDisposable
{
    public GameWorld Current { get; private set; } = initial;
    public GameWorld Replace(GameWorld next) { var previous = Current; Current = next; return previous; }
    public void Dispose() => Current.Dispose();
}

// All state whose identity changes on restore. The HWND, command queue, device stream and
// performance preferences outlive it. A candidate has its own mounts, decoder workers and GL targets.
internal sealed class GameWorld : IDisposable
{
    private readonly Stack<IDisposable> owned = [];
    private T Own<T>(T value) where T : IDisposable { owned.Push(value); return value; }
    internal GameFileSystem Files { get; }
    internal VfsScriptSource Scripts { get; }
    internal TranslationSession Translations { get; }
    internal FontProvider Fonts { get; }
    internal PresentationRenderer Renderer { get; }
    internal GameMediaCache Media { get; }
    internal VmTextMeasurer Text { get; }
    internal MixerAudioHost Audio { get; }
    internal LmVm Vm { get; }
    internal ScenePresenter Presenter { get; }
    internal SceneInput Input { get; }
    internal LocalizationOverlay Overlay { get; }
    internal PresentationList GameScene { get; set; } = new([]);
    internal string? HistoricalSummary { get; set; }
    internal GameWorld(GameOptions options, GameFileSystem files, VfsScriptSource scripts, TranslationSession translations,
        LmEncoding encoding, PlayerWindow window, SystemFontCatalog catalog, CacheLifetime cache, PerformanceSettings settings,
        Lazy<MeltySynth.SoundFont?> bank, PlayerLog log, PerformanceLog? perf, Action<string> resourceWarning, Action<string> fontWarning,
        PlayerFontSettings? fontSettings, ConsoleLocale locale, DialogSlot dialogs, Win32PathDialogs? paths, bool scenarioPanel,
        Action<LmVm> initialize, (int Width, int Height) logicalSize, bool detachOnFailure, SnapshotLocale? selection = null, SessionScheduler? scheduler = null, Action? toggleConsole = null)
    {
        Files = Own(files); Scripts = scripts; Translations = translations;
        try
        {
            Fonts = Own(new FontProvider(catalog, translations.Package?.Manifest.Fonts));
            Fonts.LoadPixelFonts(files, encoding.GameEncoding, resourceWarning);
            Renderer = Own(new PresentationRenderer(logicalSize.Width, logicalSize.Height, window.FramebufferWidth, window.FramebufferHeight, Fonts, cache)
                { TextureBudgetBytes = settings.Texture.Value, FontAtlasBudgetBytes = settings.Atlas.Value });
            var backend = new FfmpegBackend(diagnostic: message => log.Write(LogLevel.Warn, LogSource.Media, message));
            Media = new(files, encoding.GameEncoding, settings.Image.Value, cache, backend)
            {
                ReuseReadOnlyArchiveStills = options.FrameDriver is null && options.FrameObserver is null,
                ImageInvalidated = Renderer.Invalidate
            };
            Text = new(Fonts, Media, options.Font ?? translations.Package?.Manifest.Fonts.FirstOrDefault()) { OutputScale = Renderer.Viewport.Scale };
            Audio = Own(new MixerAudioHost(new AudioMixer(), options.VirtualTime || options.NoAudio, bank, settings.Audio.Value, backend, cache));
            var video = Own(new FfmpegVideoHost(backend, Audio) { ImageInvalidated = Renderer.Invalidate, DebugDiagnostic = message => log.Write(LogLevel.Debug, LogSource.Media, message) });
            if (perf is not null) { Media.Operation = perf.Operation; Audio.Operation = perf.Operation; Fonts.Operation = perf.Operation; Renderer.Operation = perf.Operation; }
            var capture = new RendererScreenCapture { Renderer = Renderer };
            var system = new PlayerSystemHost(files, files.SaveDirectory!, encoding, window, capture, !options.Hidden && !options.VirtualTime && options.Scenario is null);
            var vmOptions = scheduler is null ? new VmOptions { CollectCoverage = options.CollectCoverage, CalendarClock = options.IsInteractive ? TimeProvider.System : null } :
                new VmOptions { CollectCoverage = options.CollectCoverage, InstructionsPerUpdate = scheduler.Budget, MaximumStackDepth = scheduler.StackDepth,
                    InstantText = scheduler.InstantText, CalendarEpoch = scheduler.CalendarEpoch, CalendarClock = scheduler.WallCalendar ? TimeProvider.System : null };
            Vm = Own(new LmVm(scripts, vmOptions,
                encoding, Text, Audio, capture, system, video) { Files = files });
            Vm.MediaFrameInfoProvider = source => Media.FrameInfo(source);
            Vm.Diagnostics.Trace += entry => { if (entry.Kind is not ("dispatch" or "batch") || Vm.Options.TraceInstructions) log.VmEntry(entry); };
            initialize(Vm);
            Presenter = new(Vm, Media, Text, Fonts); capture.Presenter = Presenter;
            Input = new(Vm, Presenter) { ReadClipboard = Raylib.GetClipboardText_, WriteClipboard = Raylib.SetClipboardText };
            Overlay = Own(new LocalizationOverlay(translations, files, Vm, Fonts, Text, catalog, selection?.Font ?? options.Font,
                selection is null ? options.LocalizationActions : null, fontWarning, fontSettings, OperatingSystem.IsWindows() && options.AllowsDeveloperWindows ? Win32FontDialog.ForWindow(window.Handle) :
#if MAC_TOOLS
                    OperatingSystem.IsMacOS() && options.AllowsDeveloperWindows ? events => new MacFontDialog(events, () => toggleConsole?.Invoke()) :
#endif
                    null,
                selection?.Scale ?? options.FontScale) { PickerLocale = locale, Dialogs = dialogs, PathDialogs = paths,
                ChooseTranslation = OperatingSystem.IsMacOS() && options.AllowsDeveloperWindows ? MacDialogs.ChooseTranslation : null,
                ShowToasts = options.AllowsDeveloperWindows || options.ForceToasts,
                FeedbackTime = options.FeedbackTime, ScenarioPanelV1 = scenarioPanel, FeedbackLog = (s, error) => log.Write(error ? LogLevel.Warn : LogLevel.Info, LogSource.Console, s) });
            if (selection is not null) Overlay.UseSnapshotFont(selection.Font, selection.Scale);
            Media.Diagnostic = Vm.ReportMissingResource;
        }
        catch { if (detachOnFailure) Vm?.DetachSession(); Dispose(); throw; }
    }
    internal void Discard() { Vm.DetachSession(); Dispose(); }
    internal bool Composing(PlayerWindow window) => window.Composing || Vm.FocusedControl?.Control.Edit.Composition.Length > 0;
    internal UiText? Blocked(PlayerWindow window, bool ignoreInput = false)
    {
        if (Overlay.DialogOpen || Vm.SystemHost is PlayerSystemHost { DialogOpen: true }) return UiText.SnapWhyDialog;
        if (Composing(window)) return UiText.SnapWhyIme;
        if (!ignoreInput && (window.InputHeld || Vm.Input.LeftDown || Vm.Input.RightDown || Vm.Input.KeysDown.Count != 0 || Input.Captured is not null)) return UiText.SnapWhyInput;
        if (Vm.Scene.Objects.Any(o => o.Kind == SceneObjectKind.Movie && Vm.Video.GetPlayback(o.Name) is { Playing: true } or { Paused: true })) return UiText.SnapWhyVideo;
        return null;
    }
    internal FrozenSession Freeze(PlaybackTime clock, SessionLock[] locks, bool flipRegistered, bool historicalDisplay, Dictionary<string, bool> ime)
    {
        var screen = Renderer.CaptureGameLayer();
        var summary = HistoricalSummary ?? MessageSummary(GameScene, new(0, 0, Vm.Width, Vm.Height));
        return Audio.WithFrozenPlayback(audio => new FrozenSession(Vm.CaptureSession(), audio, Input.CapturePointer(), clock, locks,
            Renderer.CaptureTransition(), screen, summary, DateTimeOffset.Now, flipRegistered, historicalDisplay, new(Scripts.SourceHashes), ime));
    }
    internal static string MessageSummary(PresentationList scene, RectF screen)
    {
        foreach (var item in scene.Items.Reverse())
        {
            if (item is WaveItem wave && MessageSummary(wave.Children, screen) is { Length: > 0 } nested) return nested;
            if (item is not TextItem { FromMessage: true, Alpha: > 0 } words) continue;
            var clip = ScenePresenter.Intersect(item.Clip, screen); var text = new System.Text.StringBuilder(); float? row = null;
            foreach (var e in words.Layout.Elements)
            {
                if (e.IsRuby || e.Fragment is not TextRun { Visible: true }) continue;
                float alpha = words.Opacities is { } opacity && e.RevealIndex < opacity.Count ? opacity[e.RevealIndex] : TextLayoutResult.RevealOpacity(e.RevealIndex, words.RevealProgress);
                var bounds = new RectF(words.Position.X + e.Position.X, words.Position.Y + e.Position.Y, e.Size.X, e.Size.Y);
                if (alpha <= 0 || ScenePresenter.Intersect(bounds, clip) is not { Width: > 0, Height: > 0 }) continue;
                if (row.HasValue && row != e.Position.Y) text.Append(' ');
                row = e.Position.Y; text.Append(e.Text);
            }
            var summary = string.Join(' ', text.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (summary.Length == 0) continue;
            var chars = System.Globalization.StringInfo.ParseCombiningCharacters(summary);
            return chars.Length > 40 ? summary[..chars[40]] + "…" : summary;
        }
        return "";
    }

    internal VariableInspector Prepare(SessionData state, Dictionary<string, byte[]> blocks, ConsoleLocale ui)
    {
        if (state.Ime is null || !state.Clock.IsMax && !PlaybackClock.Supports(state.Clock.Speed) || state.Clock.Remainder is < 0 or > 3 || state.Clock.Fraction is < 0 or >= 1 || state.Clock.Now < state.Vm.Time || state.Width is <= 0 or > 16384 ||
            state.Height is <= 0 or > 16384 || (long)state.Width * state.Height > 32_000_000) throw new InvalidDataException("Invalid snapshot clock or output dimensions.");
        Renderer.Resize(state.Width, state.Height); Text.OutputScale = Renderer.Viewport.Scale;
        Vm.RestoreSession(blocks["slot"], blocks["supplement"], state.Vm, blocks.Where(p => p.Key.StartsWith("mem/", StringComparison.Ordinal))
            .ToDictionary(p => p.Key[4..], p => p.Value, StringComparer.OrdinalIgnoreCase));
        foreach (var (path, expected) in state.ScriptSources)
        {
            var resolved = Files.Resolve(path);
            if (resolved is null || SnapshotFile.Hash(Files.ReadView(resolved).Span) != expected)
                throw new SnapshotRestoreFailure(resolved?.Layer == GameFileLayer.Translation ? UiText.SnapWhyLocale : UiText.SnapWhyGame);
        }
        Audio.RestoreSession(state.Audio, Files.ReadAllBytes);
        var inspector = new VariableInspector(Vm, ui) { Package = Translations.Package }; inspector.RestoreLocks(state.Locks);
        Renderer.BeginFrame(); var scene = Presenter.Build(); Input.RestorePointer(state.Pointer);
        GameScene = Presenter.Hover is null ? scene : Presenter.Build(); Renderer.SetScene(GameScene);
        if (SnapshotFile.Transition(state, blocks) is { } transition) Renderer.RestoreTransition(transition);
        Renderer.Render(TimeSpan.FromMilliseconds(Vm.Now), drawToWindow: false); Renderer.EndFrame();
        if (state.HistoricalDisplay) Renderer.RestoreDisplayedFrame(new(state.Width, state.Height, blocks["display"]));
        return inspector;
    }
    public void Dispose() { while (owned.TryPop(out var value)) value.Dispose(); }
}
