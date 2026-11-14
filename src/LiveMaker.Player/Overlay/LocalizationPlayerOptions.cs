using System.Text.Json;

namespace LiveMaker.Player.Overlay;

/// <summary>Single registration point for localization CLI options, independent of the window shell.</summary>
public static class LocalizationPlayerOptions
{
    public const string Usage = """
        Localization: [--lang LANG] [--translations DIR] [--font NAME] [--l10n-actions FILE.json]
        F6 menu, F7 language, F8 font, F9 reload, F10 layout bounds.
        """;

    public static bool TryParse(string[] arguments, ref int index, GameOptions current, out GameOptions result)
    {
        result = current;
        string key = arguments[index];
        if (key is not ("--lang" or "--translations" or "--font" or "--l10n-actions")) return false;
        if (++index >= arguments.Length) throw new ArgumentException("Missing value for " + key);
        string value = arguments[index];
        result = key switch
        {
            "--lang" => current with { Language = value },
            "--translations" => current with { TranslationsDirectory = value },
            "--font" => current with { Font = value },
            _ => current with { LocalizationActions = ReadActions(value) }
        };
        return true;
    }

    public static IReadOnlyList<LocalizationAction> ReadActions(string path)
    {
        var actions = JsonSerializer.Deserialize<List<LocalizationAction>>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Localization actions must be an array.");
        if (actions.Any(a => a is null || a.TimeMs < 0 || a.Action is not ("language" or "font" or "reload" or "layout" or "menu")))
            throw new InvalidDataException("Localization actions require nonnegative timeMs and language/font/reload/layout/menu action.");
        return actions;
    }
}
