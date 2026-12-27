using LiveMaker.Core.Host;

namespace LiveMaker.Player.Diagnostics;

internal sealed record SaveLocationUiSnapshot(
    SaveLocationMode DefaultMode,
    SaveLocationMode? GameMode,
    string? CustomPath,
    string GameDirectory,
    string ActiveDirectory,
    bool CommandLineOverride);

internal sealed record SaveLocationEdit(SaveLocationMode DefaultMode, SaveLocationMode? GameMode, string? CustomPath);

/// <summary>Game-thread facade for the save-location editor and the savedir command.</summary>
internal sealed class SaveLocationController(SaveLocation active)
{
    private readonly string root = PlayerDataPaths.Root;
    private readonly SaveLocation active = active;
    internal Action<SaveLocationUiSnapshot>? OpenWindow { get; set; }

    internal SaveLocationUiSnapshot Snapshot()
    {
        var preferences = SaveLocationPreferences.Load(root);
        var game = preferences.ForGame(active.GameDirectory);
        return new(preferences.DefaultMode, game?.Mode, game?.Mode == SaveLocationMode.Custom ? game.Path : null, active.GameDirectory,
            active.SaveDirectory, active.CommandLineOverride);
    }

    internal string Execute(string? arg, string? operand, ConsoleLocale ui)
    {
        if (arg is null) return Describe(ui);
        switch (arg.ToLowerInvariant())
        {
            case "edit":
                if (OpenWindow is null) throw new FormatException(ui.Format(UiText.Unavailable, "savedir edit"));
                OpenWindow(Snapshot()); return ui[UiText.SaveLocOpened];
            case "mode":
                if (operand is null || SaveLocationResolver.ParseMode(operand) is not { } mode || mode == SaveLocationMode.Custom)
                    throw BadPath(ui);
                return ApplyEdit(new(mode, Snapshot().GameMode, Snapshot().CustomPath), ui);
            case "game":
                return ApplyGame(operand, ui);
            default:
                if (SaveLocationResolver.ParseMode(arg) is { } shorthand && shorthand != SaveLocationMode.Custom)
                    return ApplyGame(SaveLocationResolver.ModeName(shorthand), ui);
                return ApplyGame(arg, ui);
        }
    }

    internal DebugReply Apply(SaveLocationEdit edit, ConsoleLocale ui)
    {
        try { return new(true, ApplyEdit(edit, ui)); }
        catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
        { return new(false, e is ArgumentException ? BadPath(ui).Message : e.Message); }
    }

    private string ApplyGame(string? value, ConsoleLocale ui)
    {
        var snapshot = Snapshot();
        if (value is null or "default") return ApplyEdit(new(snapshot.DefaultMode, null, null), ui);
        if (SaveLocationResolver.ParseMode(value) is { } mode && mode != SaveLocationMode.Custom)
            return ApplyEdit(new(snapshot.DefaultMode, mode, null), ui);
        try { return ApplyEdit(new(snapshot.DefaultMode, SaveLocationMode.Custom, SaveLocationResolver.ValidateCustomPath(value, active.GameDirectory)), ui); }
        catch (ArgumentException) { throw BadPath(ui); }
    }

    private string ApplyEdit(SaveLocationEdit edit, ConsoleLocale ui)
    {
        if (edit.DefaultMode == SaveLocationMode.Custom || edit.GameMode == SaveLocationMode.Custom && edit.CustomPath is null)
            throw BadPath(ui);
        string key = SaveLocationResolver.NormalizeGameDirectory(active.GameDirectory);
        var current = SaveLocationPreferences.Load(root);
        var games = new Dictionary<string, SaveLocationOverride>(current.Games, StringComparer.OrdinalIgnoreCase);
        if (edit.GameMode is null) games.Remove(key);
        else
        {
            string? path = edit.GameMode == SaveLocationMode.Custom ? SaveLocationResolver.ValidateCustomPath(edit.CustomPath, active.GameDirectory) : null;
            games[key] = new(edit.GameMode.Value, path);
        }
        new SaveLocationPreferences(edit.DefaultMode, games).Save(root);
        string mode = edit.GameMode is { } selected ? SaveLocationResolver.ModeName(selected) : SaveLocationResolver.ModeName(edit.DefaultMode);
        string reply = ui.Format(UiText.SaveLocSaved, mode);
        return active.CommandLineOverride ? reply + "\n" + ui[UiText.SaveLocCliOverride] : reply;
    }

    private string Describe(ConsoleLocale ui)
    {
        var snapshot = Snapshot();
        return ui.Format(UiText.SaveLocCurrent, snapshot.ActiveDirectory) +
            (snapshot.CommandLineOverride ? "\n" + ui[UiText.SaveLocCliOverride] : "");
    }

    private static FormatException BadPath(ConsoleLocale ui) => new(ui[UiText.SaveLocBadPath]);
}
