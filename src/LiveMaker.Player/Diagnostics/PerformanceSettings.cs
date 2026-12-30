using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LiveMaker.Core.Host;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Diagnostics;

/// <summary>A launch override never becomes a saved value, even when another preference is written.
/// An explicit menu edit replaces the launch value for this session; reset reinstates it.</summary>
internal sealed class PerformanceSetting<T>(T fallback, T? launch = null, T? environment = null) where T : struct
{
    internal T? Saved { get; set; }
    internal bool Edited { get; private set; }
    internal T Value => !Edited && launch.HasValue ? launch.Value : Saved ?? environment ?? fallback;
    internal UiText Source => !Edited && launch.HasValue ? UiText.PsCli : Saved.HasValue ? UiText.PsSaved : UiText.PsDefault;
    private bool CanOmit(T v) => EqualityComparer<T>.Default.Equals(v, fallback) && EqualityComparer<T>.Default.Equals(v, environment ?? fallback);
    internal T? ForFile => Saved is T value && !CanOmit(value) ? value : null;
    internal void Set(T value) { Edited = true; Saved = CanOmit(value) ? null : value; }
    internal void Reset() { Edited = false; Saved = null; }
}

/// <summary>Game-thread preferences. Retain unknown JSON, including siblings of known nested fields.</summary>
internal sealed class PerformanceSettings
{
    private const string MemorySaverKey = "memorySaver";
    private const string ThemeKey = "theme";
    private readonly PlayerFontSettings? game;
    private readonly Action<string> warn, info;
    private readonly ConsoleLocale ui;
    private readonly bool persistent;
    private readonly bool memorySaverActive;
    private JsonObject document = new();
    internal string GlobalPath { get; }
    internal string GamePath { get; }
    internal PerformanceSetting<int> FrameCap { get; } = new(60);
    internal PerformanceSetting<bool> Vsync { get; } = new(false);
    internal PerformanceSetting<bool> Minimized { get; } = new(false);
    internal PerformanceSetting<bool> MemorySaver { get; } = new(false);
    internal PerformanceSetting<UiThemeMode> Theme { get; }
    private MasterAudioController? masterAudio;
    internal MasterAudioController MasterAudio => masterAudio ??= new(this);
    internal event Action? GlobalSaved;
    internal PerformanceSetting<int> MasterVolume { get; } = new(100);
    internal PerformanceSetting<bool> Muted { get; } = new(false);
    internal PerformanceSetting<long> Image { get; }
    internal PerformanceSetting<long> Texture { get; }
    internal PerformanceSetting<long> Audio { get; }
    internal PerformanceSetting<long> Atlas { get; }
    internal PerformanceSetting<int> IdleSeconds { get; }
    internal PerformanceSetting<LogLevel> FileLevel { get; }
    internal PerformanceSetting<LogLevel> RayLevel { get; }
    internal PerformanceSetting<double> Scale { get; }
    internal CacheBudgets Budgets => new(Image.Value, Texture.Value, Audio.Value, Atlas.Value);

    internal PerformanceSettings(GameOptions options, string saveDirectory, PlayerFontSettings? game, Action<string> warn, Action<string> info, string? root = null, ConsoleLocale? locale = null, bool? memorySaverActive = null)
    {
        this.warn = warn; this.info = info; this.game = game; ui = locale ?? ConsoleLocale.Create(options.ConsoleLanguage);
        persistent = options.AllowsDeveloperWindows;
        this.memorySaverActive = memorySaverActive ?? MemorySaverLaunch.CurrentLevel > 0;
        GlobalPath = GlobalFile(root);
        GamePath = Path.GetFullPath(Path.Combine(saveDirectory, "player-settings.json"));
        var defaults = CacheBudgets.Default; var preset = options.PresetOverride;
        Image = new(defaults.Image, options.ImageOverride ?? preset?.Image); Texture = new(defaults.Texture, options.TextureOverride ?? preset?.Texture);
        Audio = new(defaults.Audio, options.AudioOverride ?? preset?.Audio); Atlas = new(defaults.Atlas, options.AtlasOverride ?? preset?.Atlas);
        IdleSeconds = new(CacheLifetime.DefaultIdleSeconds, options.IdleOverride);
        FileLevel = LogPreference("LM_FILE_LOG_LEVEL", PlayerLog.DefaultFileMinimum, options.FileLevelOverride);
        RayLevel = LogPreference("LM_RAYLIB_LOG_LEVEL", LogLevel.Info, options.RayLevelOverride);
        Scale = new(1, options.ScaleOverride);
        Theme = new(UiThemeMode.Auto, options.ThemeOverride);
        if (!persistent) return;
        Scale.Saved = game?.WindowScale;
        try
        {
            document = ReadGlobal(GlobalPath) ?? throw new JsonException(ui[UiText.PsExpectedObject]);
            _ = Read<int>(document, "version", n => Integer(n) is 1 ? 1 : null);
            FrameCap.Saved = Read<int>(document, "frameCap", n => Integer(n) is int cap && cap is 0 or >= 15 and <= 360 ? cap : null);
            Vsync.Saved = Read<bool>(document, "vsync", Boolean); Minimized.Saved = Read<bool>(document, "minimizedCap", Boolean);
            MemorySaver.Saved = Read<bool>(document, MemorySaverKey, Boolean);
            Theme.Saved = Read<UiThemeMode>(document, ThemeKey, ParseTheme);
            MasterVolume.Saved = Read<int>(document, "masterVolume", n => Integer(n) is int volume && volume is >= 0 and <= 100 ? volume : null);
            Muted.Saved = Read<bool>(document, "muted", Boolean);
            var cache = Group("cache");
            Image.Saved = Budget("imageMb"); Texture.Saved = Budget("textureMb"); Audio.Saved = Budget("audioMb"); Atlas.Saved = Budget("atlasMb");
            IdleSeconds.Saved = Read<int>(cache, "idleSeconds", n => Integer(n) is int s && CacheLifetime.ValidIdleSeconds(s) ? s : null);
            long? Budget(string name) => Read<long>(cache, name, n => Integer(n) is int m && m is >= 0 and <= 4096 ? m * CacheBudgets.MiB : null);
            var log = Group("log"); FileLevel.Saved = Read<LogLevel>(log, "file", Level); RayLevel.Saved = Read<LogLevel>(log, "raylib", Level);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or IOException or UnauthorizedAccessException) { Warn(e); }
    }

    private static string GlobalFile(string? root) => Path.GetFullPath(Path.Combine(root ?? PlayerDataPaths.Root, "settings.json"));
    private static JsonObject? ReadGlobal(string path) => File.Exists(path) ? JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject : new();

    private static UiThemeMode? ParseTheme(JsonValue value) => value.TryGetValue<string>(out var s) ? UiTheme.Parse(s) : null;
    internal static UiThemeMode ReadTheme(string? root = null)
    {
        try { return ReadGlobal(GlobalFile(root))?[ThemeKey] is JsonValue value ? ParseTheme(value) ?? UiThemeMode.Auto : UiThemeMode.Auto; }
        catch (Exception e) when (e is JsonException or ArgumentException or IOException or UnauthorizedAccessException) { return UiThemeMode.Auto; }
    }

    // The launcher edits just this key, before game-specific preferences have been constructed.
    internal static void SaveTheme(UiThemeMode mode, string? root = null)
    {
        string path = GlobalFile(root);
        var data = ReadGlobal(path) ?? throw new JsonException(ConsoleLocale.Create()[UiText.PsExpectedObject]);
        WriteTheme(data, mode);
        PlayerJsonFile.Replace(path, data, PerformanceSettingsJson.Default.JsonObject);
    }
    private static void WriteTheme(JsonObject data, UiThemeMode mode)
    {
        if (mode == UiThemeMode.Auto) data.Remove(ThemeKey);
        else data[ThemeKey] = mode.ToString().ToLowerInvariant();
    }

    // The relay has no game or log yet. Normal startup reports malformed settings to the game log.
    internal static bool ReadMemorySaver(string? root = null)
    {
        try { return ReadGlobal(GlobalFile(root ?? PlayerDataPaths.StartupSettingsRoot))?[MemorySaverKey] is JsonValue value && Boolean(value) == true; }
        catch (Exception e) when (e is JsonException or ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }

    internal string MemorySaverState(ConsoleLocale ui) => ui.State(MemorySaver.Value) +
        (MemorySaver.Value != memorySaverActive ? ui[UiText.MemSaverPending] : "");

    private static PerformanceSetting<LogLevel> LogPreference(string variable, LogLevel fallback, LogLevel? launch)
    {
        // A valid environment default matters even with a CLI override: explicitly choosing the
        // standard preset must survive the next launch with that same environment. An invalid
        // environment variable still cannot defeat an explicit valid launch argument.
        try { return new(fallback, launch, PlayerLog.EnvironmentLevel(variable, fallback)); }
        catch (FormatException) when (launch.HasValue) { return new(fallback, launch); }
    }

    private static int? Integer(JsonValue n) => n.TryGetValue<int>(out var i) ? i : null;
    private static bool? Boolean(JsonValue n) => n.TryGetValue<bool>(out var b) ? b : null;
    private static LogLevel? Level(JsonValue n) => n.TryGetValue<string>(out var s) && Enum.GetNames<LogLevel>().Contains(s, StringComparer.OrdinalIgnoreCase) ? Enum.Parse<LogLevel>(s, true) : null;
    private T? Read<T>(JsonObject? parent, string name, Func<JsonValue, T?> parse) where T : struct
    {
        if (parent is null || !parent.TryGetPropertyValue(name, out var node)) return null;
        if (node is JsonValue value && parse(value) is T valid) return valid;
        Invalid(name); return null;
    }
    private JsonObject? Group(string name)
    {
        if (!document.TryGetPropertyValue(name, out var n)) return null;
        if (n is JsonObject group) return group;
        Invalid(name); return null;
    }
    private void Invalid(string field) => info(ui.Format(UiText.PsInvalidField, field, GlobalPath));
    private void Warn(Exception e) => warn(ui.Format(UiText.PsSettingsError, GlobalPath, e.Message));

    internal void RememberScale(double value)
    {
        Scale.Set(value);
        if (persistent) game?.SetWindowScale(value);
    }
    internal void Reset()
    {
        if (OperatingSystem.IsWindows()) { Theme.Set(UiThemeMode.Auto); UiTheme.Set(Theme.Value); }
        FrameCap.Reset(); Vsync.Reset(); Minimized.Reset(); MasterAudio.Reset(); Image.Reset(); Texture.Reset(); Audio.Reset(); Atlas.Reset(); IdleSeconds.Reset(); FileLevel.Reset(); RayLevel.Reset(); Scale.Reset();
        if (persistent && game?.WindowScale is not null) game.SetWindowScale(1);
        SaveGlobal(memorySaver: false, skipUnchanged: true);
    }
    internal void SaveGlobal(bool? memorySaver = null, bool skipUnchanged = false)
    {
        if (!persistent) return;
        try
        {
            var next = (JsonObject)document.DeepClone();
            if (OperatingSystem.IsWindows()) WriteTheme(next, Theme.ForFile ?? UiThemeMode.Auto);
            Put(next, "frameCap", FrameCap.ForFile); Put(next, "vsync", Vsync.ForFile); Put(next, "minimizedCap", Minimized.ForFile);
            Put(next, "masterVolume", MasterVolume.ForFile); Put(next, "muted", Muted.ForFile);
            bool enabled = memorySaver ?? MemorySaver.Value;
            Put(next, MemorySaverKey, enabled ? true : null);
            var cache = next["cache"] as JsonObject ?? new();
            Put(cache, "imageMb", Image.ForFile / CacheBudgets.MiB); Put(cache, "textureMb", Texture.ForFile / CacheBudgets.MiB);
            Put(cache, "audioMb", Audio.ForFile / CacheBudgets.MiB); Put(cache, "atlasMb", Atlas.ForFile / CacheBudgets.MiB);
            Put(cache, "idleSeconds", IdleSeconds.ForFile);
            var log = next["log"] as JsonObject ?? new();
            Put(log, "file", FileLevel.ForFile?.ToString().ToLowerInvariant()); Put(log, "raylib", RayLevel.ForFile?.ToString().ToLowerInvariant());
            Put(next, "cache", cache.Count == 0 ? null : cache); Put(next, "log", log.Count == 0 ? null : log);
            if (skipUnchanged && JsonNode.DeepEquals(document, next)) return;
            next["version"] = 1;
            PlayerJsonFile.Replace(GlobalPath, next, PerformanceSettingsJson.Default.JsonObject);
            document = next;
            MemorySaver.Set(enabled); // The menu represents what the next process can actually read.
            GlobalSaved?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { Warn(e); }
        static void Put(JsonObject o, string name, JsonNode? n) { if (n is null) o.Remove(name); else o[name] = n; }
    }

    internal string Describe(ConsoleLocale ui, double appliedScale, bool explicitSize)
    {
        string Row(UiText name, object value, UiText source) => ui.Format(UiText.PsSetting, ui[name], value, ui[source]);
        string Budget(UiText name, PerformanceSetting<long> b) => Row(name, MiBLabel(b.Value), b.Source);
        string themeValue = ui[UiTheme.Name(Theme.Value)];
        string[] rows = [Row(UiText.CCap, FrameCap.Value == 0 ? ui[UiText.CUnlimited] : FrameCap.Value, FrameCap.Source),
            Row(UiText.CVsync, ui.State(Vsync.Value), Vsync.Source), Row(UiText.PsMinimized, ui.State(Minimized.Value), Minimized.Source),
            Row(UiText.MemSaverName, MemorySaverState(ui), MemorySaver.Source),
            .. OperatingSystem.IsWindows() ? new[] { Row(UiText.ThemeMenu, themeValue, Theme.Source) } : [],
            Budget(UiText.PsImage, Image), Budget(UiText.PsTexture, Texture), Budget(UiText.PsAudio, Audio), Budget(UiText.PsAtlas, Atlas),
            Row(UiText.AudioSettingVolume, MasterVolume.Value + "%", MasterVolume.Source), Row(UiText.AudioSettingMute, ui.State(Muted.Value), Muted.Source),
            Row(UiText.CacheIdle, CacheBudgets.IdleLabel(ui, IdleSeconds.Value), IdleSeconds.Source),
            Row(UiText.FileLevel, FileLevel.Value.ToString().ToLowerInvariant(), FileLevel.Source), Row(UiText.RayLevel, RayLevel.Value.ToString().ToLowerInvariant(), RayLevel.Source),
            Row(UiText.CSize, appliedScale.ToString("0.##×", CultureInfo.InvariantCulture), explicitSize && !Scale.Edited ? UiText.PsCli : Scale.Source),
            ui.Format(UiText.PsGlobalPath, GlobalPath), ui.Format(UiText.PsGamePath, GamePath)];
        return string.Join('\n', rows);
    }
    internal static string MiBLabel(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{(double)bytes / CacheBudgets.MiB:0.##} MiB");
}

[JsonSerializable(typeof(JsonObject))]
internal sealed partial class PerformanceSettingsJson : JsonSerializerContext;
