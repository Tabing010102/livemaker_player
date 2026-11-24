using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed record RecentGame(string Path, string Title, string? Translation, DateTimeOffset LastPlayed)
{
    internal bool Exists => Directory.Exists(Path) || File.Exists(Path);
    internal string TimeLabel(ConsoleLocale ui, DateTime today)
    {
        var local = LastPlayed.LocalDateTime; string time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return local.Date == today.Date ? ui.Format(UiText.PathToday, time) : local.Date == today.Date.AddDays(-1) ? ui.Format(UiText.PathYesterday, time) :
            local.ToString(local.Year == today.Year ? "MM-dd HH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
internal sealed record RecentDocument(int Version, RecentGame[] Games);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RecentDocument))]
internal sealed partial class RecentJson : JsonSerializerContext;

internal sealed class RecentGames(Action<string> warn)
{
    private static string FilePath => Path.Combine(PlayerDataPaths.Root, "recent-games.json");
    internal RecentGame[] Read()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            if (JsonSerializer.Deserialize(File.ReadAllBytes(FilePath), RecentJson.Default.RecentDocument) is not { Version: 1, Games: { } games })
                throw new JsonException("Invalid recent-games.json.");
            return games.Where(g => g != null && !string.IsNullOrWhiteSpace(g.Path) && Path.IsPathFullyQualified(g.Path) && !string.IsNullOrWhiteSpace(g.Title)).OrderByDescending(g => g.LastPlayed)
                .DistinctBy(g => g.Path, StringComparer.OrdinalIgnoreCase).Take(20).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { warn($"Recent games: {e.Message}"); return []; }
    }
    internal void Started(string path, string? title, string? translation, DateTimeOffset time)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        Change(games => games.Where(g => !Same(g.Path, path)).Prepend(new(path, string.IsNullOrWhiteSpace(title) ? Path.GetFileName(path) : title, translation, time)));
    }
    internal void Finished(string path, string? translation) => Change(games => games.Select(g => Same(g.Path, path) ? g with { Translation = translation } : g));
    internal void Remove(string path) => Change(games => games.Where(g => !Same(g.Path, path)));
    private static bool Same(string a, string b) => StringComparer.OrdinalIgnoreCase.Equals(a, Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)));
    private void Change(Func<RecentGame[], IEnumerable<RecentGame>> modify)
    {
        try
        {
            using var mutex = new Mutex(false, "LiveMakerPlayer.RecentGames.v1");
            try { if (!mutex.WaitOne(TimeSpan.FromSeconds(2))) throw new IOException("Recent games file is busy."); } catch (AbandonedMutexException) { }
            try { PlayerJsonFile.Replace(FilePath, new RecentDocument(1, modify(Read()).OrderByDescending(g => g.LastPlayed).Take(20).ToArray()), RecentJson.Default.RecentDocument); }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warn($"Recent games: {e.Message}"); }
    }
}
