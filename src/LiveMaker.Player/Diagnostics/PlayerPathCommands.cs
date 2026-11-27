using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Explicit path commands also work through the embedding port without a Windows UI or playback tuning.</summary>
internal sealed class PlayerPathCommands(LocalizationOverlay overlay, GameScreenshots screenshots, Action<string> openGame)
{
    internal void Rebind(GameWorld world) => overlay = world.Overlay;
    internal static bool Handles(string name) => name is "language" or "shot" or "open";
    internal IEnumerable<string> LanguageIds => overlay.Languages.Select(l => l.Language);
    internal string Execute(CommandSpec cmd, string? arg, ConsoleLocale ui, string? operand)
    {
        switch (cmd.Name)
        {
            case "shot":
                if (arg is not null && !string.Equals(Path.GetExtension(arg), ".png", StringComparison.OrdinalIgnoreCase)) throw cmd.Invalid(ui);
                return ui.Format(UiText.Shot, screenshots.Save(arg));
            case "open": openGame(!string.IsNullOrWhiteSpace(arg) ? arg : throw cmd.Invalid(ui)); return ui.Format(UiText.PathOpening, arg);
        }
        string? option = arg?.ToLowerInvariant();
        if (operand is not null && option is not ("add" or "remove")) throw cmd.Invalid(ui);
        switch (option)
        {
            case "add": return overlay.AddTranslation(!string.IsNullOrWhiteSpace(operand) ? operand : throw cmd.Invalid(ui), commandReply: true);
            case "remove": return overlay.RemoveTranslation(operand);
            case "sources": return overlay.ListSources();
            case "list": return string.Join('\n', overlay.Languages.Select(l => LocalizationOverlay.LanguageLabel(l, ui, false)).Prepend("original"));
            case "next": case "prev": overlay.ApplyAction("language", overlay.NextLanguage(option == "next" ? 1 : -1)); break;
            case "original": overlay.ApplyAction("language"); break;
            case null: break;
            default:
                var language = overlay.Languages.FirstOrDefault(l => l.Language.Equals(arg, StringComparison.OrdinalIgnoreCase));
                if (language is null || language.Missing) throw new FormatException(ui.Format(UiText.LanguageMissing, arg!));
                overlay.ApplyAction("language", language.Language); break;
        }
        return $"{ui[UiText.GameLanguage]}: {overlay.Language ?? "original"}";
    }
}
