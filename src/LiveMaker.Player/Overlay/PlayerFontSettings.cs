using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Core.Localization;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Overlay;

/// <summary>Interactive, per-game preferences. A preview and a command-line override never enter this store.</summary>
internal sealed class PlayerFontSettings
{
    private readonly string path;
    private readonly bool readFailed;
    private readonly Action<string> warn, info;
    private readonly ConsoleLocale ui;
    private readonly Dictionary<string, string> fonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> scales = new(StringComparer.OrdinalIgnoreCase);
    private string[] sources = [];
    private SavedLanguage? selected;
    private Dictionary<string, JsonElement>? extra;
    internal double? WindowScale { get; private set; }
    private Dictionary<string, Dictionary<string, string>> packages = new(StringComparer.OrdinalIgnoreCase);
    private string[] assetPacks = [];

    internal static PlayerFontSettings? ForGame(GameOptions options, string directory, Action<string> warn, Action<string> info, ConsoleLocale? ui = null) =>
        options.AllowsDeveloperWindows ? new(directory, warn, info, ui ?? ConsoleLocale.Create(options.ConsoleLanguage)) : null;

    private PlayerFontSettings(string directory, Action<string> warn, Action<string> info, ConsoleLocale ui)
    {
        this.warn = warn; this.info = info; this.ui = ui; path = Path.Combine(directory, "player-settings.json");
        try
        {
            if (!File.Exists(path)) return;
            var saved = JsonSerializer.Deserialize(File.ReadAllBytes(path), FontSettingsJson.Default.FontPreferences);
            if (saved is not { Version: 1, Fonts: not null }) throw new JsonException("Invalid player settings version or fonts object.");
            extra = saved.Extra;
            if (saved.WindowScale.ValueKind == JsonValueKind.Number && saved.WindowScale.TryGetDouble(out double scale) && WindowSizing.Scales.Contains(scale)) WindowScale = scale;
            else if (saved.WindowScale.ValueKind != JsonValueKind.Undefined) info(ui.Format(UiText.PsInvalidField, "windowScale", path));
            foreach (var (key, value) in saved.Fonts) if (!string.IsNullOrWhiteSpace(value)) fonts[key] = value;
            if (saved.FontScales.ValueKind == JsonValueKind.Object)
                foreach (var property in saved.FontScales.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int n) && n is >= 50 and <= 200)
                    { if (n != 100) scales[property.Name] = n; }
                    else info($"Ignoring invalid font scale for '{property.Name}'. Expected an integer from 50 to 200.");
                }
            else if (saved.FontScales.ValueKind != JsonValueKind.Undefined) info("Ignoring invalid fontScales object.");
            sources = (saved.TranslationSources ?? []).Where(s => !string.IsNullOrWhiteSpace(s) && Path.IsPathFullyQualified(s)).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            selected = string.IsNullOrWhiteSpace(saved.Language?.Name) ? null : saved.Language;
            if (saved.SourcePackages is not null) packages = new(saved.SourcePackages, StringComparer.OrdinalIgnoreCase);
            assetPacks = (saved.AssetPacks ?? []).Where(Path.IsPathFullyQualified).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            readFailed = true;
            ReportError(e);
        }
    }

    internal string? Get(string language, Func<string, bool> installed)
    {
        if (!fonts.TryGetValue(language, out var name)) return null;
        if (installed(name)) return name;
        info($"Ignoring unavailable saved font '{name}' for '{language}'."); return null;
    }

    internal int GetScale(string language) => scales.GetValueOrDefault(language, 100);
    private void RememberScale(string language, int n)
    {
        if (n is < 50 or > 200) throw new ArgumentOutOfRangeException(nameof(n));
        if (n == 100) scales.Remove(language); else scales[language] = n;
    }
    internal void SetScale(string language, int n) { RememberScale(language, n); Save(); }

    internal void SetWindowScale(double scale)
    {
        if (!WindowSizing.Scales.Contains(scale)) throw new ArgumentOutOfRangeException(nameof(scale));
        WindowScale = scale == 1 ? null : scale; Save();
    }

    internal void Set(string language, string? name, int? scale = null)
    {
        if (name is null) fonts.Remove(language); else fonts[language] = name;
        if (scale is int n) RememberScale(language, n);
        Save();
    }

    internal string? Restore(TranslationSession session, string? commandLineLanguage)
    {
        session.Discover();
        foreach (string source in sources)
        {
            try
            {
                var addition = session.Sources.Add(source);
                if (addition is null) info($"Translation source not found: {source}");
                var known = packages.GetValueOrDefault(source) ?? [];
                if (addition is null && known.Count == 0)
                {
                    string name = selected is { } last && StringComparer.OrdinalIgnoreCase.Equals(source, last.Source) ? last.Name : Path.GetFileName(source);
                    known[StringComparer.OrdinalIgnoreCase.Equals(name, Path.GetFileName(source)) ? "." : name] = name;
                }
                if (addition is null || known.Count != 0 && session.Sources.External.Contains(source, StringComparer.OrdinalIgnoreCase))
                    session.Sources.RememberOffline(source, known.Select(p => (p.Key, p.Value)));
            }
            catch (Exception e) when (TranslationSources.IsSourceError(e)) { warn($"Translation source ({source}): {e.Message}"); }
        }
        if (commandLineLanguage is not null) return commandLineLanguage;
        if (selected is null) return null;
        var entry = session.Sources.Find(selected.Source, selected.Name);
        if (entry is not null && TranslationSources.IsPackage(entry.Directory)) return entry.Language;
        info($"Saved translation not found: {selected.Source ?? session.Sources.BuiltIn} ({selected.Name}); using original."); return null;
    }

    internal void Remember(TranslationSession session, bool languageChanged)
    {
        sources = [.. session.Sources.External];
        var languages = session.Sources.Languages;
        packages = sources.ToDictionary(s => s, s => languages.Where(l => StringComparer.OrdinalIgnoreCase.Equals(l.Source, s))
            .ToDictionary(l => Path.GetRelativePath(s, l.Directory), l => l.DisplayName), StringComparer.OrdinalIgnoreCase);
        if (languageChanged) selected = session.Sources.Find(session.Language) is { } entry ? new(entry.Source, entry.Name) : null;
        else if (selected?.Source is { } removed && !sources.Contains(removed, StringComparer.OrdinalIgnoreCase)) selected = null;
        Save();
    }
    internal IReadOnlyList<string> RestoreAssetPacks() => assetPacks;
    internal void RememberAssetPacks(IEnumerable<string> paths) { assetPacks = paths.Where(Path.IsPathFullyQualified).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); Save(); }
    private void Save()
    {
        if (readFailed) return; // Preserve the unreadable file and keep edits in memory for this session.
        try { PlayerJsonFile.Replace(path, new FontPreferences(1, fonts, sources, selected, packages.Count == 0 ? null : packages)
            { FontScales = scales.Count == 0 ? default : JsonSerializer.SerializeToElement(scales, FontSettingsJson.Default.DictionaryStringInt32),
                WindowScale = WindowScale is double s && s != 1 ? JsonSerializer.SerializeToElement(s, FontSettingsJson.Default.Double) : default,
                AssetPacks = assetPacks.Length == 0 ? null : assetPacks, Extra = extra }, FontSettingsJson.Default.FontPreferences); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ReportError(e); }
    }
    private void ReportError(Exception e) => warn(ui.Format(UiText.PsSettingsError, path, e.Message));
}

internal sealed record SavedLanguage(string? Source, string Name);
internal sealed record FontPreferences(int Version, Dictionary<string, string> Fonts, string[]? TranslationSources, SavedLanguage? Language,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, Dictionary<string, string>>? SourcePackages)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string[]? AssetPacks { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public JsonElement FontScales { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public JsonElement WindowScale { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FontPreferences))]
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(double))]
internal sealed partial class FontSettingsJson : JsonSerializerContext;
