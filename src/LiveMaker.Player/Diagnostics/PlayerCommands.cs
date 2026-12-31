using System.Globalization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Only constructed for interactive games. Effects run at the same frame boundary as VM inspection.</summary>
internal sealed class PlayerCommands(PlayerWindow window, PerformanceTitle title, LocalizationOverlay overlay, LmVm vm,
    PlaybackTuning tuning, string saveDirectory, PlayerPathCommands paths, RecentGame[] recent, PerformanceCommands performance,
    string? dataDirectory = null, SaveLocationController? saveLocations = null, GameFileSystem? files = null, PlayerFontSettings? fontSettings = null) : IDebugPlayer
{
    internal Action<SpeedDialogSnapshot>? OpenSpeedDialog { get; set; }
    internal Action<AudioDialogSnapshot>? OpenAudioDialog { get => performance.OpenAudioDialog; set => performance.OpenAudioDialog = value; }
    internal void Rebind(GameWorld world)
    {
        overlay = world.Overlay; vm = world.Vm; files = world.Files; fontFamilies = null;
        sampleStart = null; frames = actualFps = 0;
    }
    public string Execute(CommandSpec cmd, string? arg, ConsoleLocale ui, string? operand = null)
    {
        if (PlayerPathCommands.Handles(cmd.Name)) return paths.Execute(cmd, arg, ui, operand);
        if (cmd.Name == "savedir") return saveLocations?.Execute(arg, operand, ui) ?? throw new FormatException(ui.Format(UiText.Unavailable, cmd.Name));
        string? option = arg?.ToLowerInvariant();
        if (cmd.Name is "cache" or "gc" or "settings" or "memsaver" or "mute" or "volume" || cmd.Name == "perf" && option == "record")
        {
            string reply = performance.Execute(cmd, option, operand, ui);
            if (cmd.Name == "mute" || cmd.Name == "volume" && option is not (null or "edit")) overlay.Notify(AudioToast(performance, ui));
            return reply;
        }
        if (cmd.Name == "assets") return Assets(arg, operand, cmd, ui);
        if (operand is not null) throw cmd.Invalid(ui);
        switch (cmd.Name)
        {
            case "perf":
                if (option is null or "next") title.NextPage();
                else title.Show(option switch { "0" or "off" => PerformancePage.Off, "1" => PerformancePage.Frames,
                    "2" => PerformancePage.Vm, "3" => PerformancePage.Runtime, _ => throw cmd.Invalid(ui) });
                return $"{ui[UiText.Perf]}: {(title.Page == PerformancePage.Off ? ui.State(false) : ((int)title.Page).ToString(CultureInfo.InvariantCulture))}";
            case "overlay": case "layout":
                if (option is not (null or "on" or "off")) throw cmd.Invalid(ui);
                bool menu = cmd.Name == "overlay";
                overlay.ApplyAction(menu ? "menu" : "layout", option);
                return $"{ui[menu ? UiText.Overlay : UiText.Layout]}: {ui.State(menu ? overlay.Visible : overlay.DebugLayout)}";
            case "font":
                switch (option)
                {
                    case "pick": return ui[overlay.OpenFontPicker() ? UiText.FontOpened : UiText.FontPicker];
                    case "cancel": overlay.CloseFontPicker(); return ui[UiText.FontClosed];
                    case "list": return string.Join('\n', overlay.FontChoices().Select(f => f ?? "default"));
                    case "next": case "prev": overlay.ApplyAction("font", overlay.NextFont(option == "next" ? 1 : -1)); break;
                    case "default": overlay.ApplyAction("font"); break;
                    case null: break;
                    default:
                        if (!overlay.HasFont(arg!)) throw new FormatException(ui.Format(UiText.FontMissing, arg!));
                        overlay.ApplyAction("font", arg); break;
                }
                return $"{ui[UiText.Font]}: {overlay.FontOverride ?? ui[UiText.DefaultFont]}";
            case "reload": overlay.ApplyAction("reload"); return ui[UiText.Reloaded];
            case "fontscale": return overlay.FontScaleCommand(cmd, arg, ui);
            case "full":
                window.SetFullscreen(option switch { null => !window.Fullscreen, "on" => true, "off" => false, _ => throw cmd.Invalid(ui) });
                SyncFullscreen(); return $"{ui[UiText.Fullscreen]}: {ui.State(window.Fullscreen)}";
            case "scale":
                if (option is "+" or "-") window.StepScale(option == "+" ? 1 : -1);
                else if (arg is not null)
                {
                    if (!double.TryParse(arg, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double scale) || !WindowSizing.Scales.Contains(scale)) throw cmd.Invalid(ui);
                    window.SetScale(scale);
                }
                if (arg is not null) SyncFullscreen();
                return $"{ui[UiText.Scale]}: {WindowCaption.ScaleLabel(window.Viewport.Scale)}";
            case "quit": window.RequestClose(); return ui[UiText.Closing];
            case "speed" when option == "edit":
                if (OpenSpeedDialog is null) throw new FormatException(ui.Format(UiText.Unavailable, "speed edit"));
                OpenSpeedDialog(new(tuning.Speed, tuning.IsMax)); return ui[UiText.SpeedOpened];
            default: return tuning.Execute(cmd, arg, ui);
        }
        void SyncFullscreen() => vm.Expressions.Resolve("@FullScr")!.Set(window.Fullscreen);
    }

    internal static string AudioToast(PerformanceCommands performance, ConsoleLocale ui) =>
        performance.Muted ? ui[UiText.AudioMutedToast] : ui.Format(UiText.AudioUnmutedToast, performance.MasterVolume);
    private int actualFps, frames;
    private long? sampleStart;
    private string[]? fontFamilies;

    private string Assets(string? arg, string? operand, CommandSpec cmd, ConsoleLocale ui)
    {
        if (files is null) throw new FormatException(ui.Format(UiText.Unavailable, "assets"));
        string action = arg?.ToLowerInvariant() ?? "list";
        switch (action)
        {
            case "list":
                if (operand is not null) throw cmd.Invalid(ui);
                return files.AssetPacks.Count == 0 ? ui[UiText.AssetsNoneActive] : string.Join('\n', files.AssetPacks.Select((p, i) => $"{i + 1}: {p.Id} = {p.Directory}"));
            case "add":
                if (operand is null) throw cmd.Invalid(ui);
                if (!Directory.Exists(operand)) throw new FormatException(ui.Format(UiText.AssetsNotFound, operand));
                string added;
                try { added = files.MountAssetPack(operand); }
                catch (InvalidDataException) { throw new FormatException(ui.Format(UiText.AssetsInvalid, operand)); }
                fontSettings?.RememberAssetPacks(files.AssetPacks.Select(p => p.Directory)); return ui.Format(UiText.AssetsAdded, added);
            case "remove":
                if (operand is null || !files.UnmountAssetPack(operand)) throw new FormatException(ui.Format(UiText.AssetsNotFound, operand ?? ""));
                fontSettings?.RememberAssetPacks(files.AssetPacks.Select(p => p.Directory)); return ui.Format(UiText.AssetsRemoved, operand);
            case "clear":
                if (operand is not null) throw cmd.Invalid(ui);
                files.ClearAssetPacks(); fontSettings?.RememberAssetPacks([]); return ui[UiText.AssetsCleared];
            default: throw cmd.Invalid(ui);
        }
    }

    internal void CountFrame()
    {
        long now = Environment.TickCount64;
        if (sampleStart is not { } start) { sampleStart = now; return; }
        frames++;
        if (now - start < 500) return;
        actualFps = (int)Math.Round(frames * 1000.0 / (now - start));
        frames = 0; sampleStart = now;
    }

    public DebugPlayerStatus Status() => new(window.Fullscreen, window.Viewport.Scale, tuning.Speed, tuning.FrameCap, tuning.Vsync,
        title.Page, overlay.Visible, overlay.DebugLayout, overlay.Language,
        overlay.Languages.FirstOrDefault(l => l.Language.Equals(overlay.Language, StringComparison.OrdinalIgnoreCase))?.DisplayName,
        [.. overlay.Languages], overlay.FontOverride, actualFps, saveDirectory) { SpeedIsMax = tuning.IsMax, ActualSpeed = tuning.ActualSpeed, SpeedStationary = tuning.SpeedStationary,
        FontScale = overlay.FontScale, GameDirectory = overlay.GameDirectory,
        DataDirectory = dataDirectory ?? saveDirectory, Recent = [.. recent],
            MinimizedCap = tuning.MinimizedCap, MemorySaver = performance.MemorySaver, Budgets = performance.Budgets, IdleSeconds = performance.IdleSeconds, RecordingLeft = performance.RecordingLeft,
            AssetPacks = files is null ? [] : [.. files.AssetPacks], MasterVolume = performance.MasterVolume, Muted = performance.Muted, AudioVersion = performance.AudioVersion };

    public CacheDialogSnapshot CacheSnapshot() => performance.Snapshot();

    public IEnumerable<string> Candidates(string command) => command switch
    {
        "language" => paths.LanguageIds,
        "assets" => files?.AssetPacks.Select(p => p.Id) ?? [],
        "font" => fontFamilies ??= OperatingSystem.IsWindows() ? Win32ConsoleFontNames.EnglishFamilies().Where(overlay.HasFont).ToArray()
            : overlay.FontChoices().OfType<string>().ToArray(),
        _ => []
    };
}

internal sealed class PlaybackTuning(PlaybackClock clock, Action<int> limitFrames, Action<bool> syncFrames, Action<int, bool, double> updateTitle, PerformanceSettings? settings = null)
{
    private int fps = 60;
    private bool vsync, minimized;
    internal bool MinimizedCap { get; private set; }
    internal int FrameCap => fps;
    internal bool Vsync => vsync;
    internal double Speed => clock.Speed;
    internal bool IsMax => clock.IsMax;
    internal double? ActualSpeed => tracker.ActualSpeed;
    internal bool SpeedStationary => tracker.IsStationary;
    private readonly ActualSpeedTracker tracker = new();
    private int Target => minimized && MinimizedCap ? 10 : fps;
    private void Changed() { tracker.Reset(); updateTitle(Target, vsync, clock.IsMax ? double.PositiveInfinity : clock.Speed); }
    internal void ObserveSpeed(long gameTime, long wallTime, bool paused, bool splash, bool stationary) => tracker.Observe(gameTime, wallTime, paused, splash, stationary);
    internal void WindowMinimized(bool value)
    {
        int previous = Target; minimized = value;
        if (Target != previous) { limitFrames(Target); Changed(); }
    }
    internal void Restore()
    {
        if (settings is null) return;
        fps = settings.FrameCap.Value; MinimizedCap = settings.Minimized.Value;
        if (vsync != settings.Vsync.Value) syncFrames(vsync = settings.Vsync.Value);
        limitFrames(Target); Changed();
    }

    public string Execute(CommandSpec cmd, string? arg, ConsoleLocale ui)
    {
        string? option = arg?.ToLowerInvariant();
        switch (cmd.Name)
        {
            case "fps":
                if (option is not null)
                {
                    int value = option == "unlimited" ? 0 : int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out int cap) && cap is >= 15 and <= 360 ? cap : throw cmd.Invalid(ui);
                    fps = value; limitFrames(Target); Changed(); settings?.FrameCap.Set(value); settings?.SaveGlobal();
                }
                return $"{ui[UiText.Fps]}: {(fps == 0 ? "unlimited" : fps.ToString(CultureInfo.InvariantCulture))}";
            case "vsync":
                if (option is not null)
                {
                    bool value = option switch { "on" => true, "off" => false, _ => throw cmd.Invalid(ui) };
                    syncFrames(value); vsync = value; Changed(); settings?.Vsync.Set(value); settings?.SaveGlobal();
                }
                return $"{ui[UiText.Vsync]}: {ui.State(vsync)}";
            case "minimized":
                MinimizedCap = option switch { "on" => true, "off" => false, _ => throw cmd.Invalid(ui) };
                limitFrames(Target); Changed(); settings?.Minimized.Set(MinimizedCap); settings?.SaveGlobal();
                return $"{ui[UiText.PsMinimized]}: {ui.State(MinimizedCap)}";
            case "speed":
                if (option is not null)
                {
                    if (option == "max") clock.SetMax();
                    else if (!double.TryParse(option, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double rate) || !PlaybackClock.Supports(rate)) throw cmd.Invalid(ui);
                    else clock.SetRate(rate);
                    Changed();
                }
                string targetLabel = WindowCaption.SpeedLabel(clock.Speed, clock.IsMax, null, false);
                string actualLabel = tracker.ActualSpeed is { } actual ? PlaybackSpeedText.Number(actual) : "—";
                return ui.Format(UiText.SpeedStatusActual, targetLabel, actualLabel);
            default: throw cmd.Invalid(ui);
        }
    }
}
