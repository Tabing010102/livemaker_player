using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveMaker.Player.Overlay;

/// <summary>Interactive, per-game preferences. A preview and a command-line override never enter this store.</summary>
internal sealed class PlayerFontSettings
{
    private readonly string path;
    private readonly Action<string> warn, info;
    private readonly Dictionary<string, string> fonts = new(StringComparer.OrdinalIgnoreCase);

    internal static PlayerFontSettings? ForGame(GameOptions options, string directory, Action<string> warn, Action<string> info) =>
        options.AllowsDeveloperWindows ? new(directory, warn, info) : null;

    private PlayerFontSettings(string directory, Action<string> warn, Action<string> info)
    {
        this.warn = warn; this.info = info; path = Path.Combine(directory, "player-settings.json");
        try
        {
            if (!File.Exists(path)) return;
            var saved = JsonSerializer.Deserialize(File.ReadAllBytes(path), FontSettingsJson.Default.FontPreferences);
            if (saved is not { Version: 1, Fonts: not null }) throw new JsonException("Invalid font settings version or fonts object.");
            foreach (var (key, value) in saved.Fonts) if (!string.IsNullOrWhiteSpace(value)) fonts[key] = value;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { ReportError(e); }
    }

    internal string? Get(string language, Func<string, bool> installed)
    {
        if (!fonts.TryGetValue(language, out var name)) return null;
        if (installed(name)) return name;
        info($"Ignoring unavailable saved font '{name}' for '{language}'."); return null;
    }

    internal void Set(string language, string? name)
    {
        if (name is null) fonts.Remove(language); else fonts[language] = name;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new FontPreferences(1, fonts), FontSettingsJson.Default.FontPreferences));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ReportError(e); }
        finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
    private void ReportError(Exception e) => warn($"Font settings ({path}): {e.Message}");
}

internal sealed record FontPreferences(int Version, Dictionary<string, string> Fonts);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FontPreferences))]
internal sealed partial class FontSettingsJson : JsonSerializerContext;
