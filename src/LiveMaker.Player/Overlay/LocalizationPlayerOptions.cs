using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveMaker.Player.Overlay;

/// <summary>Single registration point for localization CLI options, independent of the window shell.</summary>
public static class LocalizationPlayerOptions
{
    public const string Usage = """
        Localization: [--lang LANG] [--translations DIR] [--font NAME] [--l10n-actions FILE.json]
        F6 menu, F7 language, F8 font, F9 reload, F10 layout bounds.
        """;
    public const string Shortcuts = "F6 menu, F7 language, F8 font, F9 reload, F10 layout bounds. F11 / Alt+Enter fullscreen.";
    public static IReadOnlyList<PlayerOption> Definitions { get; } = new PlayerOption[]
    {
        new("--lang", "LANG", "Select a translation language (default original).", (o,v) => o with { Language = v }),
        new("--translations", "DIR", "External root containing language subdirectories.", (o,v) => o with { TranslationsDirectory = v }),
        new("--font", "NAME", "Override font name.", (o,v) => o with { Font = v }),
        new("--l10n-actions", "FILE.json", "Timed language/font/reload/layout/menu actions.", (o,v) => o with { LocalizationActions = ReadActions(v!) })
    };

    public static bool TryParse(string[] arguments, ref int index, GameOptions current, out GameOptions result)
    {
        result = current;
        string key = arguments[index];
        var option = Definitions.FirstOrDefault(o => o.Names == key);
        if (option is null) return false;
        if (++index >= arguments.Length) throw new ArgumentException("Missing value for " + key);
        string value = arguments[index];
        result = option.Apply(current, value);
        return true;
    }

    public static IReadOnlyList<LocalizationAction> ReadActions(string path)
    {
        var actions = JsonSerializer.Deserialize(File.ReadAllText(path), LocalizationActionsJson.Default.ListLocalizationAction)
            ?? throw new InvalidDataException("Localization actions must be an array.");
        if (actions.Any(a => a is null || a.TimeMs < 0 || a.Action is not ("language" or "font" or "reload" or "layout" or "menu")))
            throw new InvalidDataException("Localization actions require nonnegative timeMs and language/font/reload/layout/menu action.");
        return actions;
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(List<LocalizationAction>))]
internal partial class LocalizationActionsJson : JsonSerializerContext;
