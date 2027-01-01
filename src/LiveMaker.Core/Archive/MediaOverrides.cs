using System.Text.Json;

namespace LiveMaker.Core.Archive;

public enum MediaCategory
{
    Image,
    Audio,
    Video,
}

public enum MediaFitMode
{
    Contain,
    Cover,
    Native,
}

public static class MediaFitModeParser
{
    public static MediaFitMode Parse(string? value, MediaFitMode fallback = MediaFitMode.Contain) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "contain" => MediaFitMode.Contain,
            "cover" => MediaFitMode.Cover,
            "native" => MediaFitMode.Native,
            null or "" => fallback,
            _ => throw new InvalidDataException($"Unknown media fit mode '{value}'."),
        };
}

public sealed record MediaOverrideManifest(int Version, MediaFitMode DefaultFit,
    IReadOnlyDictionary<string, MediaFitMode> Overrides)
{
    public static MediaOverrideManifest Read(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var v) ||
            v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int version) || version != 1)
            throw new InvalidDataException("Unsupported media override manifest version.");
        var defaultFit = MediaFitModeParser.Parse(root.TryGetProperty("defaultFit", out var fit) ? fit.GetString() : null);
        var overrides = new Dictionary<string, MediaFitMode>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("overrides", out var values) && values.ValueKind == JsonValueKind.Object)
            foreach (var item in values.EnumerateObject())
            {
                string pathKey = GamePath.Normalize(item.Name);
                overrides[pathKey] = MediaFitModeParser.Parse(item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() : null, defaultFit);
            }
        return new(version, defaultFit, overrides);
    }

    public static MediaOverrideManifest Default { get; } = new(1, MediaFitMode.Contain,
        new Dictionary<string, MediaFitMode>(StringComparer.OrdinalIgnoreCase));
}

public sealed record MediaFrameInfo(int Width, int Height, int Count, IReadOnlyList<int> DelaysMs)
{
    public static MediaFrameInfo Still(int width, int height) => new(width, height, 1, [0]);
}

public sealed record AssetPackMount(string Id, string Directory, string FilesDirectory, MediaOverrideManifest Manifest);

public sealed class MediaOverrideIndex
{
    private static readonly string[] ImageExtensions = [".gal", ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tga", ".tif", ".tiff"];
    private static readonly string[] AudioExtensions = [".wav", ".ogg", ".mp3", ".flac", ".aac", ".m4a", ".opus", ".wma", ".mid"];
    private static readonly string[] VideoExtensions = [".mp4", ".webm", ".mkv", ".mov", ".avi", ".wmv", ".mpg", ".mpeg", ".ogv", ".gif", ".webp"];
    private readonly Dictionary<string, string> exact = new(StringComparer.OrdinalIgnoreCase);
    private readonly record struct Match(string Relative, string Physical, int Priority = 0);
    private readonly Dictionary<MediaCategory, Dictionary<string, Match>> stems = [];
    private readonly Dictionary<MediaCategory, Dictionary<string, Match>> frameDirectories = [];
    public string Root { get; }

    public MediaOverrideIndex(string root)
    {
        Root = Path.GetFullPath(root);
        if (!Directory.Exists(Root)) return;
        foreach (var path in Directory.EnumerateFiles(Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            string relative = GamePath.Normalize(Path.GetRelativePath(Root, path));
            if (relative.Equals("assets.json", StringComparison.OrdinalIgnoreCase) || relative.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)) continue;
            if (Category(Path.GetExtension(path)) is not { } category) continue;
            exact[relative] = path;
            AddStem(relative, path, category);
            // GIF and WebP are images, but also accepted at the end of the video fallback list.
            if (category == MediaCategory.Image && Priority(relative, MediaCategory.Video) >= 0)
                AddStem(relative, path, MediaCategory.Video);
        }
        foreach (var path in Directory.EnumerateDirectories(Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (!Path.GetFileName(path).EndsWith(".frames", StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(path, "frames.json"))) continue;
            string relative = GamePath.Normalize(Path.GetRelativePath(Root, path));
            string withoutFrames = relative[..^7];
            if (Category(Path.GetExtension(withoutFrames)) is not { } category) category = MediaCategory.Image;
            string stem = Stem(withoutFrames).ToString().ToUpperInvariant();
            var suffix = relative.AsSpan(stem.Length);
            string spelling = suffix.Equals(".gal.frames", StringComparison.OrdinalIgnoreCase) ? stem + ".gal.frames" :
                suffix.Equals(".frames", StringComparison.OrdinalIgnoreCase) ? stem + ".frames" : relative;
            Map(frameDirectories, category)[stem] = new(spelling, path);
        }
    }

    public bool TryResolve(string requested, MediaCategory category, out (string Relative, string Physical, bool Frames) result)
        => TryResolveNormalized(GamePath.ParseReference(requested).Path, category, out result);

    internal bool TryResolveNormalized(string path, MediaCategory category, out (string Relative, string Physical, bool Frames) result)
    {
        if (exact.TryGetValue(path, out var physical) && Category(Path.GetExtension(path)) == category)
        { result = (path, physical, false); return true; }
        var stem = Stem(path);
        if (stems.TryGetValue(category, out var files) && files.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(stem, out var match))
        { result = (match.Relative, match.Physical, false); return true; }
        if (frameDirectories.Count > 0 && frameDirectories.TryGetValue(category, out var frames) &&
            frames.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(stem, out match))
        { result = (match.Relative, match.Physical, true); return true; }
        result = default; return false;
    }

    public static MediaCategory? Category(string extension) => extension.ToLowerInvariant() switch
    {
        ".gal" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" or ".gif" or ".tga" or ".tif" or ".tiff" => MediaCategory.Image,
        ".wav" or ".ogg" or ".mp3" or ".wma" or ".mid" or ".flac" or ".aac" or ".m4a" or ".opus" => MediaCategory.Audio,
        ".mpg" or ".mpeg" or ".avi" or ".wmv" or ".mp4" or ".ogv" or ".mov" or ".mkv" or ".webm" => MediaCategory.Video,
        _ => null,
    };

    private static string[] Extensions(MediaCategory category) => category switch
    {
        MediaCategory.Image => ImageExtensions,
        MediaCategory.Audio => AudioExtensions,
        MediaCategory.Video => VideoExtensions,
        _ => [],
    };
    private void AddStem(string relative, string physical, MediaCategory category)
    {
        var files = Map(stems, category);
        string key = Stem(relative).ToString().ToUpperInvariant();
        int rank = Priority(relative, category);
        if (!files.TryGetValue(key, out var current) || rank <= current.Priority)
            files[key] = new(key + Extensions(category)[rank], physical, rank);
    }

    private static int Priority(string path, MediaCategory category) => Array.IndexOf(Extensions(category), Path.GetExtension(path).ToLowerInvariant());
    private static Dictionary<string, Match> Map(Dictionary<MediaCategory, Dictionary<string, Match>> index, MediaCategory category) =>
        index.TryGetValue(category, out var map) ? map : index[category] = new(StringComparer.OrdinalIgnoreCase);

    private static ReadOnlySpan<char> Stem(string path)
    {
        int dot = path.LastIndexOf('.');
        return dot > path.LastIndexOf('\\') ? path.AsSpan(0, dot) : path.AsSpan();
    }
}
