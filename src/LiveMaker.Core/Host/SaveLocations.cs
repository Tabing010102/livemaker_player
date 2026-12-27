using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Host;

public enum SaveLocationMode
{
    GameData,
    PlayerData,
    GameNative,
    Custom,
}

public sealed record SaveLocationOverride(SaveLocationMode Mode, string? Path = null);

/// <summary>Persistent global and per-game save-location preferences.</summary>
public sealed record SaveLocationPreferences(SaveLocationMode DefaultMode, IReadOnlyDictionary<string, SaveLocationOverride> Games)
{
    public static SaveLocationPreferences Empty { get; } = new(SaveLocationMode.GameData,
        new Dictionary<string, SaveLocationOverride>(StringComparer.OrdinalIgnoreCase));

    public SaveLocationOverride? ForGame(string gameDirectory) =>
        Games.TryGetValue(SaveLocationResolver.NormalizeGameDirectory(gameDirectory), out var value) ? value : null;

    internal static SaveLocationPreferences Load(string root)
    {
        string path = Path.Combine(root, "settings.json");
        if (!File.Exists(path)) return Empty;
        try
        {
            var document = JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject;
            var save = document?["saveLocation"] as JsonObject;
            var defaultMode = SaveLocationResolver.ParseMode(save?["defaultMode"]?.GetValue<string>()) is { } parsedDefault && parsedDefault != SaveLocationMode.Custom
                ? parsedDefault : SaveLocationMode.GameData;
            var games = new Dictionary<string, SaveLocationOverride>(StringComparer.OrdinalIgnoreCase);
            if (save?["games"] is JsonObject entries)
            {
                foreach (var (key, node) in entries)
                {
                    if (node is not JsonObject value) continue;
                    var mode = SaveLocationResolver.ParseMode(value["mode"]?.GetValue<string>());
                    if (mode is null) continue;
                    string? customPath = value["path"]?.GetValue<string>();
                    if (mode != SaveLocationMode.Custom || !string.IsNullOrWhiteSpace(customPath))
                        games[NormalizeKey(key)] = new(mode.Value, customPath);
                }
            }
            return new(defaultMode, games);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return Empty;
        }

        string NormalizeKey(string value)
        {
            try { return SaveLocationResolver.NormalizeGameDirectory(value); }
            catch (Exception) { return value; }
        }
    }

    internal void Save(string root)
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "settings.json");
        JsonObject document = [];
        try
        {
            if (File.Exists(path)) document = JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // A malformed or unreadable settings file must not be overwritten by a save-location edit.
            throw new InvalidDataException("Could not read player settings.", e);
        }

        var save = document["saveLocation"] as JsonObject ?? [];
        if (DefaultMode == SaveLocationMode.GameData) save.Remove("defaultMode");
        else save["defaultMode"] = SaveLocationResolver.ModeName(DefaultMode);
        if (Games.Count == 0)
        {
            if (save["games"] is not JsonObject entries || entries.All(pair => pair.Value is JsonObject value && SaveLocationResolver.ParseMode(value["mode"]?.GetValue<string>()) is not null))
                save.Remove("games");
        }
        else
        {
            var entries = save["games"] as JsonObject ?? [];
            foreach (var (key, node) in entries.ToArray())
            {
                if (node is JsonObject value && SaveLocationResolver.ParseMode(value["mode"]?.GetValue<string>()) is not null &&
                    !Games.ContainsKey(NormalizeGameKey(key))) entries.Remove(key);
            }
            foreach (var (game, value) in Games)
            {
                string existing = entries.Select(pair => pair.Key).FirstOrDefault(key => string.Equals(NormalizeGameKey(key), game, StringComparison.OrdinalIgnoreCase)) ?? game;
                var entry = entries[existing] as JsonObject ?? [];
                entry["mode"] = SaveLocationResolver.ModeName(value.Mode);
                if (value.Mode == SaveLocationMode.Custom) entry["path"] = value.Path;
                else entry.Remove("path");
                entries[existing] = entry;
            }
            save["games"] = entries;
        }
        if (save.Count == 0) document.Remove("saveLocation"); else document["saveLocation"] = save;

        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                    document.WriteTo(writer);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }

        static string NormalizeGameKey(string value)
        {
            try { return SaveLocationResolver.NormalizeGameDirectory(value); }
            catch (Exception) { return value; }
        }
    }
}

/// <summary>Resolved paths for one game. SaveDirectory is the user-facing active save folder.</summary>
public sealed record SaveLocation(
    string GameDirectory,
    SaveLocationMode Mode,
    string DataDirectory,
    string SaveDirectory,
    string RequestedSaveDirectory,
    string ResourceSaveDirectory,
    string SaveFilePath,
    string? OriginalBackupPath,
    SaveLocationMode ConfiguredMode,
    string? CustomPath,
    bool CommandLineOverride,
    bool IsFallback,
    string? FallbackReason,
    string? MigratedFrom)
{
    public bool IsNative => Mode == SaveLocationMode.GameNative;
}

/// <summary>Resolves save paths before any game VFS or VM object is created.</summary>
public static class SaveLocationResolver
{
    public static SaveLocation Resolve(string game, string? commandLineSaveDirectory = null,
        SaveLocationMode? commandLineMode = null, bool fresh = false, string? playerRoot = null,
        string? localAppData = null, Action<string>? info = null, Action<string>? warn = null,
        Func<string, bool>? writable = null, bool? dataEnvironmentPresent = null)
    {
        if (commandLineSaveDirectory is not null && commandLineMode is not null)
            throw new ArgumentException("--save-dir and --save-mode cannot be used together.");

        string gameDirectory = NormalizeGameDirectory(game);
        string root = Path.GetFullPath(playerRoot ?? PlayerDataPaths.Root);
        string local = localAppData is null ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : Path.GetFullPath(localAppData);
        if (local.Length == 0) local = root;
        string fallbackRoot = Path.Combine(local, "LiveMakerPlayer");
        var preferences = SaveLocationPreferences.Load(root);
        bool environmentIsolation = dataEnvironmentPresent ?? (playerRoot is not null || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LM_DATA_DIR")));

        SaveLocationMode configuredMode;
        string? customPath = null;
        bool commandLineOverride = commandLineSaveDirectory is not null || commandLineMode is not null;
        if (commandLineSaveDirectory is not null)
        {
            customPath = ValidateCustomPath(commandLineSaveDirectory, gameDirectory);
            configuredMode = SaveLocationMode.Custom;
        }
        else if (commandLineMode is { } mode)
        {
            configuredMode = mode;
        }
        else if (environmentIsolation)
        {
            configuredMode = SaveLocationMode.PlayerData;
        }
        else if (preferences.ForGame(gameDirectory) is { } gameOverride)
        {
            configuredMode = gameOverride.Mode;
            customPath = gameOverride.Mode == SaveLocationMode.Custom ? ValidateCustomPath(gameOverride.Path, gameDirectory) : null;
        }
        else
        {
            configuredMode = preferences.DefaultMode;
        }

        var requested = Build(gameDirectory, configuredMode, customPath, root);
        try
        {
            Probe(requested, writable);
            string? migrated = null;
            if (!fresh && configuredMode == SaveLocationMode.GameData)
                migrated = MigrateLegacy(gameDirectory, requested, root, fallbackRoot, info);
            return requested with { CommandLineOverride = commandLineOverride, MigratedFrom = migrated };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            string reason = e.Message;
            var fallback = Build(gameDirectory, SaveLocationMode.PlayerData, null, fallbackRoot);
            Probe(fallback, writable);
            warn?.Invoke($"Save location is not writable: {requested.SaveDirectory}; using {fallback.SaveDirectory}.");
            return fallback with { RequestedSaveDirectory = requested.RequestedSaveDirectory, ConfiguredMode = configuredMode, CommandLineOverride = commandLineOverride,
                IsFallback = true, FallbackReason = reason };
        }
    }

    internal static string NormalizeGameDirectory(string game)
    {
        string full = Path.GetFullPath(Directory.Exists(game) ? game : Path.GetDirectoryName(Path.GetFullPath(game))!);
        full = Path.TrimEndingDirectorySeparator(full);
        return OperatingSystem.IsWindows() ? full : full.Normalize();
    }

    public static SaveLocationMode? ParseMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "game-data" => SaveLocationMode.GameData,
        "player-data" => SaveLocationMode.PlayerData,
        "game-native" => SaveLocationMode.GameNative,
        "custom" => SaveLocationMode.Custom,
        _ => null,
    };

    internal static string ModeName(SaveLocationMode mode) => mode switch
    {
        SaveLocationMode.GameData => "game-data",
        SaveLocationMode.PlayerData => "player-data",
        SaveLocationMode.GameNative => "game-native",
        SaveLocationMode.Custom => "custom",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    internal static string ValidateCustomPath(string? path, string gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("Save directory must be an absolute path.", nameof(path));
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (IsSameOrAncestor(full, gameDirectory))
            throw new ArgumentException("Save directory cannot be the game directory or its parent.", nameof(path));
        return full;
    }

    private static SaveLocation Build(string game, SaveLocationMode mode, string? customPath, string root)
    {
        string data, save, resource, saveFile, backup = null!;
        switch (mode)
        {
            case SaveLocationMode.GameData:
                data = Path.Combine(game, "lmplayer_data"); save = Path.Combine(data, "save"); resource = save; saveFile = Path.Combine(save, "save.dat");
                backup = null!; break;
            case SaveLocationMode.PlayerData:
                data = VmSaveStore.DefaultDirectory(game, root); save = data; resource = data; saveFile = Path.Combine(data, "save.dat"); backup = null!; break;
            case SaveLocationMode.GameNative:
                data = Path.Combine(game, "lmplayer_data"); save = game; resource = data; saveFile = Path.Combine(game, "save.dat");
                backup = Path.Combine(data, "save.dat.orig.bak"); break;
            case SaveLocationMode.Custom:
                data = ValidateCustomPath(customPath, game); save = data; resource = data; saveFile = Path.Combine(data, "save.dat"); backup = null!; break;
            default: throw new ArgumentOutOfRangeException(nameof(mode));
        }
        return new(game, mode, data, save, save, resource, saveFile, backup, mode, customPath, false, false, null, null);
    }

    private static void Probe(SaveLocation location, Func<string, bool>? writable)
    {
        string[] paths = location.Mode switch
        {
            SaveLocationMode.GameData or SaveLocationMode.GameNative => [location.GameDirectory, location.DataDirectory],
            _ => [location.DataDirectory],
        };
        foreach (string path in paths)
        {
            if (writable is not null)
            {
                if (!writable(path)) throw new UnauthorizedAccessException($"Could not write to {path}.");
                continue;
            }
            Directory.CreateDirectory(path);
            string probe = Path.Combine(path, ".lmplayer-write-" + Guid.NewGuid().ToString("N") + ".tmp");
            try { using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
            finally { if (File.Exists(probe)) File.Delete(probe); }
        }
    }

    private static string? MigrateLegacy(string game, SaveLocation target, string root, string fallbackRoot, Action<string>? info)
    {
        if (File.Exists(target.SaveFilePath)) return null;
        string hashDirectory = VmSaveStore.DefaultDirectory(game, root);
        string[] candidates = [hashDirectory, VmSaveStore.DefaultDirectory(game, fallbackRoot)];
        foreach (string source in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string? save = File.Exists(Path.Combine(source, "save.dat")) ? Path.Combine(source, "save.dat") : null;
            string? settings = File.Exists(Path.Combine(source, "player-settings.json")) ? Path.Combine(source, "player-settings.json") : null;
            if (save is null && settings is null) continue;
            if (save is not null) AtomicCopy(save, target.SaveFilePath);
            if (settings is not null) AtomicCopy(settings, Path.Combine(target.DataDirectory, "player-settings.json"));
            info?.Invoke($"Migrated save data from {source} to {target.DataDirectory}.");
            return source;
        }
        return null;
    }

    private static void AtomicCopy(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination)) return;
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.Copy(source, temporary); File.Move(temporary, destination); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static bool IsSameOrAncestor(string possibleAncestor, string path)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string ancestor = Path.TrimEndingDirectorySeparator(possibleAncestor);
        string child = Path.TrimEndingDirectorySeparator(path);
        return string.Equals(ancestor, child, comparison) || child.StartsWith(ancestor + Path.DirectorySeparatorChar, comparison);
    }
}
