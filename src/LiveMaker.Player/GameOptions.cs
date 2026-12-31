using System.Globalization;
using LiveMaker.Core.Control;
using LiveMaker.Core.Host;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;

namespace LiveMaker.Player;

public sealed record GameOptions(string Game)
{
    public string? Language { get; init; }
    public string? TranslationsDirectory { get; init; }
    public IReadOnlyList<string> AssetPacks { get; init; } = [];
    public IReadOnlyList<LocalizationAction> LocalizationActions { get; init; } = [];
    public string? SaveDirectory { get; init; }
    public SaveLocationMode? SaveMode { get; init; }
    public int? LoadSlot { get; init; }
    public string Encoding { get; init; } = "cp932";
    public string? SoundFont { get; init; } = Environment.GetEnvironmentVariable("LM_SOUNDFONT");
    public string MidiBank { get; init; } = "auto";
    public string? Font { get; init; }
    public int? FontScale { get; init; }
    public bool Hidden { get; init; }
    internal bool ForceToasts { get; init; } // offscreen UI acceptance only
    internal TimeProvider FeedbackTime { get; init; } = TimeProvider.System;
    public bool NoAudio { get; init; }
    public bool NoSplash { get; init; }
    public bool VirtualTime { get; init; }
    public bool AutoClick { get; init; }
    public long AutoClickAfterMs { get; init; }
    public int FrameMs { get; init; } = 16;
    public int ClickMs { get; init; } = 160;
    private readonly long? exitMs;
    public long ExitMs { get => exitMs ?? (IsInteractive ? 0 : 60_000); init => exitMs = value; }
    public long WallTimeoutMs { get; init; }
    public int Frames { get; init; } = int.MaxValue;
    public int Width { get; init; }
    public int Height { get; init; }
    internal double? ScaleOverride { get; private init; }
    public double Scale { get => ScaleOverride ?? 1; init => ScaleOverride = value; }
    public bool Fullscreen { get; init; }
    public string Inactive { get; init; } = "project";
    public double Speed { get; init; } = 1;
    public bool SpeedMax { get; init; }
    public string? ScreenshotDirectory { get; init; }
    public long? ScreenshotMs { get; init; }
    public IReadOnlyList<long> CaptureTimesMs { get; init; } = [];
    public int ExitAfterPages { get; init; }
    public string? Scenario { get; init; }
    public string? Report { get; init; }
    public bool CollectCoverage { get; init; }
    public string? Log { get; init; }
    public bool? ControlEnabled { get; init; }
    public bool ControlReadOnly { get; init; }
    public bool? McpEnabled { get; init; }
    public bool? McpHttpEnabled { get; init; }
    public int? McpHttpPort { get; init; }
    public bool DebugConsole { get; init; } = Environment.GetEnvironmentVariable("LM_DEBUG_CONSOLE") == "1";
    public LogLevel ConsoleLevel { get; init; } = LogLevel.Info;
    public string? ConsoleLanguage { get; init; }
    public UiThemeMode? ThemeOverride { get; init; }
    internal LogLevel? FileLevelOverride { get; private init; }
    internal LogLevel? RayLevelOverride { get; private init; }
    public LogLevel FileLevel { get => FileLevelOverride ?? PlayerLog.EnvironmentLevel("LM_FILE_LOG_LEVEL", PlayerLog.DefaultFileMinimum); init => FileLevelOverride = value; }
    public LogLevel RaylibLevel { get => RayLevelOverride ?? PlayerLog.EnvironmentLevel("LM_RAYLIB_LOG_LEVEL", LogLevel.Info); init => RayLevelOverride = value; }
    /// <summary>Optional command port for an embedding host. A supplied port is always headless.</summary>
    public DebugCommandQueue? DebugCommands { get; init; }
    internal bool IsInteractive => !Hidden && !VirtualTime && !AutoClick && Scenario is null && Report is null &&
        ScreenshotDirectory is null && ScreenshotMs is null && CaptureTimesMs.Count == 0 && ExitAfterPages == 0 &&
        Frames == int.MaxValue && WallTimeoutMs == 0 && !CollectCoverage && LocalizationActions.Count == 0 &&
        FrameDriver is null && FrameObserver is null && DebugCommands is null;
    public bool AllowsDeveloperWindows => IsInteractive && ExitMs is 0 or 60000;
    internal bool AllowsFaultDialog => IsInteractive && ExitMs == 0;
    public string? PerfLog { get; init; }
    public PerformancePage PerfTitle { get; init; }
    public int PerfIntervalMs { get; init; } = 5000;
    internal long? ImageOverride { get; private init; }
    internal long? TextureOverride { get; private init; }
    internal long? AudioOverride { get; private init; }
    internal long? AtlasOverride { get; private init; }
    internal CacheBudgets? PresetOverride { get; init; }
    internal int? IdleOverride { get; private init; }
    public int CacheIdleSeconds { get => IdleOverride ?? CacheLifetime.DefaultIdleSeconds; init => IdleOverride = value; }
    public long ImageBudgetBytes { get => ImageOverride ?? (PresetOverride ?? CacheBudgets.Default).Image; init => ImageOverride = value; }
    public long TextureBudgetBytes { get => TextureOverride ?? (PresetOverride ?? CacheBudgets.Default).Texture; init => TextureOverride = value; }
    public long AudioBudgetBytes { get => AudioOverride ?? (PresetOverride ?? CacheBudgets.Default).Audio; init => AudioOverride = value; }
    public long FontAtlasBudgetBytes { get => AtlasOverride ?? (PresetOverride ?? CacheBudgets.Default).Atlas; init => AtlasOverride = value; }
    public string? FontCacheDirectory { get; init; }
    public Action<GameFrame>? FrameDriver { get; init; }
    /// <summary>Optional diagnostic observer, called on the presented scene before the next update/input.</summary>
    public Action<GameFrame>? FrameObserver { get; init; }
    internal Action<PresentedGameFrame>? Presented { get; init; }
    internal Action<TimeSpan>? SnapshotPause { get; init; }
    internal Func<bool>? ConfirmRestart { get; init; }
}

internal sealed record PresentedGameFrame(GameFrame Frame, Presentation.PresentationRenderer Renderer, bool Restored);

/// <summary>One option registry, including legacy spellings. Localization options can be added here.</summary>
public sealed record PlayerOption(string Names, string? Value, string Description, Func<GameOptions, string?, GameOptions> Apply);

public static class PlayerCommandLine
{
    private static int Int(string? value) => int.Parse(value!, CultureInfo.InvariantCulture);
    private static long Long(string? value) => long.Parse(value!, CultureInfo.InvariantCulture);
    private static GameOptions Speed(GameOptions options, string value)
    {
        if (value.Equals("max", StringComparison.OrdinalIgnoreCase)) return options with { SpeedMax = true };
        if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double speed) || !PlaybackClock.Supports(speed))
            throw new ArgumentException("--speed expects a value from 0.01 to 100 or max.");
        return options with { Speed = speed, SpeedMax = false };
    }
    private static readonly PlayerOption[] Options =
    [
        .. LocalizationPlayerOptions.Definitions,
        new("--encoding", "NAME", "Game encoding (default cp932).", (o,v) => o with { Encoding = v! }),
        new("--asset-pack", "DIR", "Independent media override pack; repeat for priority order.", (o,v) => o with { AssetPacks = [..o.AssetPacks, Path.GetFullPath(v!)] }),
        new("--soundfont", "FILE", "MIDI SoundFont (or LM_SOUNDFONT).", (o,v) => o with { SoundFont = v }),
        new("--midi-bank", "auto|system|none|FILE", "MIDI bank source (default auto); explicit source overrides --soundfont / LM_SOUNDFONT.", (o,v) => o with { MidiBank = v! }),
        new("--no-audio", null, "Offline audio clock, no device.", (o,_) => o with { NoAudio = true }),
        new("--no-splash", null, "Skip the startup language's splash images. / 跳过启动语言包的开场图。", (o,_) => o with { NoSplash = true }),
        new("--save-dir", "DIR", "Writable saves and per-game data directory (takes effect immediately).", (o,v) => o with { SaveDirectory = v }),
        new("--save-mode", "game-data|player-data|game-native", "Save location mode (takes effect on next launch).", (o,v) => o with { SaveMode = ParseSaveMode(v!) }),
        new("--load-slot", "N", "Load a zero-based save slot at startup.", (o,v) => o with { LoadSlot = Int(v) }),
        new("--fullscreen", null, "Start borderless fullscreen (F11 / Alt+Enter).", (o,_) => o with { Fullscreen = true }),
        new("--scale", "FACTOR", "Window scale: 0.5, 0.75, 1, 1.5, 2 (Ctrl +/-).", (o,v) => o with { Scale = double.Parse(v!, CultureInfo.InvariantCulture) }),
        new("--width", "N", "Initial client width, overrides scale.", (o,v) => o with { Width = Int(v) }),
        new("--height", "N", "Initial client height, overrides scale.", (o,v) => o with { Height = Int(v) }),
        new("--inactive", "project|pause|continue", "Focus-loss policy (hidden automation continues).", (o,v) => o with { Inactive = v! }),
        new("--speed", "0.01..100|max", "Initial game speed multiplier (0.01–100) or max (interactive only).", (o,v) => Speed(o, v!)),
        new("--hidden", null, "Create a hidden GPU window.", (o,_) => o with { Hidden = true }),
        new("--virtual-time", null, "Advance a deterministic clock without waiting.", (o,_) => o with { VirtualTime = true }),
        new("--frame-ms", "N", "Virtual milliseconds per frame (default 16).", (o,v) => o with { FrameMs = Int(v) }),
        new("--timeout-ms|--exit-ms", "N", "Playback timeout (interactive: unlimited; automation: 60000 ms; 0 unlimited).", (o,v) => o with { ExitMs = Long(v) }),
        new("--wall-timeout-ms", "N", "Real elapsed timeout (scenario default 120000).", (o,v) => o with { WallTimeoutMs = Long(v) }),
        new("--max-frames|--frames", "N", "Maximum frames.", (o,v) => o with { Frames = Int(v) }),
        new("--auto-click", null, "Automatically confirm menus/pages.", (o,_) => o with { AutoClick = true }),
        new("--click-interval-ms|--click-ms", "N", "Automatic click interval (default 160).", (o,v) => o with { ClickMs = Int(v) }),
        new("--auto-click-after-ms", "N", "Delay automatic input.", (o,v) => o with { AutoClickAfterMs = Long(v) }),
        new("--captures|--capture-dir", "DIR", "Screenshot output directory.", (o,v) => o with { ScreenshotDirectory = v }),
        new("--capture-at-ms|--capture-times", "N,N,...", "Capture each listed playback time.", (o,v) => o with { CaptureTimesMs = v!.Split(',').Select(Long).ToArray() }),
        new("--screenshot-ms", "N", "Capture at time then exit (legacy shortcut).", (o,v) => o with { ScreenshotMs = Long(v) }),
        new("--stop-after-pages|--exit-after-pages", "N", "Exit after N completed visible pages.", (o,v) => o with { ExitAfterPages = Int(v) }),
        new("--scenario", "FILE", "Run bounded JSON scenario; implies hidden virtual mode.", (o,v) => o with { Scenario = v, Hidden = true, VirtualTime = true, NoAudio = true }),
        new("--report", "FILE", "Write JSON result (scenario requires this).", (o,v) => o with { Report = v }),
        new("--perf-log", "FILE", "Write optional performance JSON lines.", (o,v) => o with { PerfLog = v }),
        new("--perf-title", "off|1|2|3", "Initial performance title: off, frames, VM or runtime (interactive only; F4 cycles).",
            (o,v) => o with { PerfTitle = v switch { "off" or "0" => PerformancePage.Off, "1" => PerformancePage.Frames, "2" => PerformancePage.Vm,
                "3" => PerformancePage.Runtime, _ => throw new ArgumentException("--perf-title expects off, 1, 2 or 3.") } }),
        new("--perf-interval-ms", "N", "Performance sampling interval (default 5000).", (o,v) => o with { PerfIntervalMs = Int(v) }),
        new("--cache-preset", "32|64|128|256|512", "Cache tier in MiB (default 128); individual budget options take precedence.", (o,v) => o with { PresetOverride = CacheBudgets.ForTier(Int(v)) ?? throw new ArgumentException("--cache-preset expects 32, 64, 128, 256 or 512.") }),
        new("--cache-idle-seconds", "N", "Evict unpinned entries idle for 5–3600 seconds (default 30; 0 disables).", (o,v) => o with { CacheIdleSeconds = Int(v) }),
        new("--image-cache-mb", "N", "Decoded image budget in MiB (default 128). Live scene references are pinned.", (o,v) => o with { ImageBudgetBytes = checked(Long(v) * 1024 * 1024) }),
        new("--texture-cache-mb", "N", "GPU texture budget in MiB (default 128).", (o,v) => o with { TextureBudgetBytes = checked(Long(v) * 1024 * 1024) }),
        new("--audio-cache-mb", "N", "PCM cache budget in MiB (default 64). Loaded voices are pinned.", (o,v) => o with { AudioBudgetBytes = checked(Long(v) * 1024 * 1024) }),
        new("--font-atlas-mb", "N", "Font atlas budget in MiB (default 16). Recycled between frames.", (o,v) => o with { FontAtlasBudgetBytes = checked(Long(v) * 1024 * 1024) }),
        new("--font-cache", "DIR", "Persistent font index directory (default save-dir/cache).", (o,v) => o with { FontCacheDirectory = v }),
        new("--coverage", null, "Include execution coverage with full corpus denominators in the JSON result.", (o,_) => o with { CollectCoverage = true }),
        new("--debug-console", null, "Open the developer console (Windows and macOS, interactive only; F3, or LM_DEBUG_CONSOLE=1).", (o,_) => o with { DebugConsole = true }),
        new("--console-lang", "zh|en", "Console UI language (default: Chinese for zh UI, otherwise English; command: lang).", (o,v) => o with { ConsoleLanguage = v!.ToLowerInvariant() }),
        new("--theme", "auto|light|dark", "Windows interface theme for this run only.", (o,v) => o with { ThemeOverride = UiTheme.Parse(v) ?? throw new ArgumentException("--theme expects auto, light or dark.") }),
        new("--log-level", "LEVEL", "Developer console minimum: trace, debug, info (default), warn, error; also adjustable in F3.", (o,v) => o with { ConsoleLevel = PlayerLog.ParseName<LogLevel>(v!) }),
        new("--file-log-level", "LEVEL", "Player file minimum (LM_FILE_LOG_LEVEL, default info; command: filelevel).", (o,v) => o with { FileLevel = PlayerLog.ParseName<LogLevel>(v!) }),
        new("--raylib-log-level", "LEVEL", "Native raylib minimum (LM_RAYLIB_LOG_LEVEL, default info; command: raylevel).", (o,v) => o with { RaylibLevel = PlayerLog.ParseName<LogLevel>(v!) }),
        new("--log", "FILE", @"UTF-8 application log; default data\logs\player.log beside the Player.", (o,v) => o with { Log = v }),
        new("--control", null, "Enable local Agent CLI control.", (o,_) => o with { ControlEnabled = true }),
        new("--no-control", null, "Disable local Agent CLI control.", (o,_) => o with { ControlEnabled = false }),
        new("--control-readonly", null, "Start local Agent control in read-only mode.", (o,_) => o with { ControlReadOnly = true, ControlEnabled = true }),
        new("--mcp", null, "Allow MCP stdio and local HTTP connections.", (o,_) => o with { McpEnabled = true, ControlEnabled = true }),
        new("--mcp-http", null, "Enable the local Streamable HTTP MCP endpoint.", (o,_) => o with { McpHttpEnabled = true, McpEnabled = true, ControlEnabled = true }),
        new("--mcp-http-port", "N", "HTTP MCP port (0 selects a free local port).", (o,v) => o with { McpHttpPort = Int(v) })
    ];
    public static string Help => "LiveMaker.Player <Game.exe|directory> [options]\n" +
        string.Join('\n', Options.Select(o => $"  {o.Names} {o.Value}\n      {o.Description}")) +
        "\n" + LocalizationPlayerOptions.Shortcuts + "\n--help / -h: show help. --demo: media demonstration. --media-probe FILE OUTDIR: decode PCM/RGBA evidence offline. Escape is delivered to the game.";

    public static GameOptions Parse(string[] args) => Parse(args, skipActionFile: false)!;

    internal static GameOptions? Parse(string[] args, bool skipActionFile)
    {
        if (args.Length == 0 || args[0].StartsWith('-')) throw new ArgumentException("Expected a game path first.");
        var options = new GameOptions(args[0]);
        for (int i = 1; i < args.Length; i++)
        {
            var option = Options.FirstOrDefault(o => o.Names.Split('|').Contains(args[i], StringComparer.Ordinal))
                ?? throw new ArgumentException($"Unknown option: {args[i]}");
            // A scripted launch never needs a GC relay. Open the action file only in the actual Player.
            if (skipActionFile && option.Names == "--l10n-actions") return null;
            string? value = option.Value is null ? null : ++i < args.Length ? args[i] : throw new ArgumentException($"Missing value for {option.Names}.");
            options = option.Apply(options, value);
        }
        Validate(options);
        return options;
    }
    public static void Validate(GameOptions o)
    {
        if (o.PerfIntervalMs < 100 || o.FrameMs <= 0 || o.ClickMs <= 0 || o.Frames <= 0 || o.ExitMs < 0 || o.ExitAfterPages < 0 || o.WallTimeoutMs < 0 ||
            o.ImageBudgetBytes < 0 || o.TextureBudgetBytes < 0 || o.AudioBudgetBytes < 0 || o.FontAtlasBudgetBytes < 0 ||
            o.AutoClickAfterMs < 0 || o.Width < 0 || o.Height < 0 || o.ScreenshotMs < 0 || o.LoadSlot < 0 || o.CaptureTimesMs.Any(t => t < 0))
            throw new ArgumentOutOfRangeException(nameof(o), "Times, counts and sizes must be nonnegative; frame/click intervals and frame count must be positive.");
        if (!WindowSizing.Scales.Contains(o.Scale)) throw new ArgumentException("Unsupported --scale.");
        if (!CacheLifetime.ValidIdleSeconds(o.CacheIdleSeconds)) throw new ArgumentException("--cache-idle-seconds expects 0 (off) or 5–3600.");
        if (o.FontScale is < 50 or > 200) throw new ArgumentException("--font-scale requires an integer from 50 to 200.");
        if (!Enum.IsDefined(o.PerfTitle)) throw new ArgumentException("Unsupported performance title page.");
        if (o.ConsoleLanguage is not (null or "zh" or "en")) throw new ArgumentException("--console-lang expects zh or en.");
        if (!o.SpeedMax && !PlaybackClock.Supports(o.Speed)) throw new ArgumentException("--speed expects a value from 0.01 to 100 or max.");
        if (o.SaveMode == SaveLocationMode.Custom) throw new ArgumentException("--save-mode does not accept custom.");
        if (o.Inactive is not ("project" or "pause" or "continue")) throw new ArgumentException("Invalid --inactive policy.");
        if (o.McpHttpPort is < 0 or > 65535 or > 0 and < 1024) throw new ArgumentException("--mcp-http-port expects 0 or 1024–65535.");
        if (o.Scenario is not null && (o.Report is null || o.ScreenshotDirectory is null))
            throw new ArgumentException("--scenario requires --report and --captures.");
        if (o.Scenario is not null && (o.AutoClick || o.FrameDriver is not null)) throw new ArgumentException("Scenario input cannot be combined with another input driver.");
    }

    private static SaveLocationMode ParseSaveMode(string value) => SaveLocationResolver.ParseMode(value) is { } mode && mode != SaveLocationMode.Custom
        ? mode : throw new ArgumentException("--save-mode expects game-data, player-data or game-native.");
}
