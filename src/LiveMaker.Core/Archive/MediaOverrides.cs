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
    private readonly Dictionary<(string Directory, string Stem, MediaCategory Category), string> stems = [];
    private readonly Dictionary<(string Directory, string Stem, MediaCategory Category), string> frameDirectories = [];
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
        }
        foreach (var path in Directory.EnumerateDirectories(Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (!Path.GetFileName(path).EndsWith(".frames", StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(path, "frames.json"))) continue;
            string relative = GamePath.Normalize(Path.GetRelativePath(Root, path));
            string withoutFrames = relative[..^7];
            if (Category(Path.GetExtension(withoutFrames)) is not { } category) category = MediaCategory.Image;
            string directory = KeyPart(Path.GetDirectoryName(withoutFrames)?.Replace('/', '\\') ?? "");
            string stem = KeyPart(Path.GetFileNameWithoutExtension(withoutFrames));
            frameDirectories[(directory, stem, category)] = path;
        }
    }

    public bool TryResolve(string requested, MediaCategory category, out (string Relative, string Physical, bool Frames) result)
    {
        string path = GamePath.ParseReference(requested).Path;
        if (exact.TryGetValue(path, out var physical) && Category(Path.GetExtension(path)) == category)
        { result = (path, physical, false); return true; }
        string directory = KeyPart(Path.GetDirectoryName(path)?.Replace('/', '\\') ?? "");
        string stem = KeyPart(Path.GetFileNameWithoutExtension(path));
        foreach (var extension in Extensions(category))
        {
            string relative = string.IsNullOrEmpty(directory) ? stem + extension : directory + "\\" + stem + extension;
            if (exact.TryGetValue(relative, out physical)) { result = (relative, physical, false); return true; }
        }
        foreach (var suffix in new[] { ".gal.frames", ".frames" })
        {
            string key = string.IsNullOrEmpty(directory) ? stem + suffix : directory + "\\" + stem + suffix;
            if (frameDirectories.TryGetValue((directory, stem, category), out physical) &&
                string.Equals(GamePath.Normalize(Path.GetRelativePath(Root, physical)), key, StringComparison.OrdinalIgnoreCase))
            { result = (key, physical, true); return true; }
        }
        if (frameDirectories.TryGetValue((directory, stem, category), out physical))
        { result = (GamePath.Normalize(Path.GetRelativePath(Root, physical)), physical, true); return true; }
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
        string directory = KeyPart(Path.GetDirectoryName(relative)?.Replace('/', '\\') ?? "");
        string stem = KeyPart(Path.GetFileNameWithoutExtension(relative));
        var key = (directory, stem, category);
        if (!stems.ContainsKey(key)) stems[key] = physical;
        else
        {
            var current = Path.GetExtension(stems[key]);
            if (Array.IndexOf(Extensions(category), Path.GetExtension(physical)) < Array.IndexOf(Extensions(category), current)) stems[key] = physical;
        }
    }

    private static string KeyPart(string value) => value.ToUpperInvariant();
}
