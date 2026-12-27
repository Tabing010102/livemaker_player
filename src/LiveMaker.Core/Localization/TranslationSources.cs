using LiveMaker.Core.Archive;

namespace LiveMaker.Core.Localization;

/// <summary>Source is null for a built-in package. Only the directory name, not manifest.language, identifies it.</summary>
public sealed record AvailableLanguage(string Language, string DisplayName, string? Source = null, string Directory = "", bool Missing = false)
{
    public string Name => Path.GetFileName(Directory);
}

public sealed record TranslationAddition(AvailableLanguage First, int Added);

/// <summary>Game-thread registry, shared by the read-only VFS mount and language selection.</summary>
public sealed class TranslationSources(string builtIn)
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly List<string> external = [];
    private readonly List<AvailableLanguage> packages = [];
    public string BuiltIn { get; } = Canonical(builtIn);
    public IReadOnlyList<string> External => external.AsReadOnly();
    public IReadOnlyList<AvailableLanguage> Languages => packages.Select(p => p with { Missing = !IsPackage(p.Directory) }).ToArray();
    public AvailableLanguage? Find(string? id) => packages.Find(p => Paths.Equals(p.Language, id));
    public AvailableLanguage? Find(string? source, string name) => packages.Find(p => Paths.Equals(p.Source, source) && Paths.Equals(p.Name, name));
    private static string Canonical(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool IsPackage(string directory) => Directory.Exists(directory) &&
        (File.Exists(Path.Combine(directory, "manifest.json")) || File.Exists(Path.Combine(directory, "assets.json")) ||
         Directory.Exists(Path.Combine(directory, "files")) || TranslationLayout.Read(directory).HasMessages());

    private static string[] Children(string root) => !Directory.Exists(root) ? [] : Directory.EnumerateDirectories(root, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint })
        .Where(IsPackage).Order(StringComparer.Ordinal).ToArray();

    public static (string Root, string[] Packages) Identify(string path)
    {
        string root = Canonical(path);
        if (IsPackage(root)) return (root, [root]);
        var children = Children(root);
        if (children.Length != 0) return (root, children);
        var nested = Path.Combine(root, "translations");
        children = Children(nested);
        return (children.Length == 0 ? root : nested, children);
    }

    internal void DiscoverBuiltIn(Action<string, Exception> warn)
    {
        foreach (string path in Identify(BuiltIn).Packages)
        {
            try { Register(null, path, TranslationPackage.ReadManifest(path).DisplayName); }
            catch (Exception e) when (IsSourceError(e)) { warn(path, e); }
        }
    }

    // Validate the entire selection before registering anything: a broken second manifest must not leave a half-added source.
    public TranslationAddition? Add(string path)
    {
        var (root, dirs) = Identify(path);
        if (dirs.Length == 0) return null;
        var validated = dirs.Select(d => (Directory: d, TranslationPackage.ReadManifest(d).DisplayName)).ToArray();
        AvailableLanguage? first = null, firstNew = null; int added = 0;
        foreach (var item in validated)
        {
            bool exists = packages.Exists(p => Paths.Equals(p.Directory, item.Directory));
            var entry = Register(Paths.Equals(root, BuiltIn) ? null : root, item.Directory, item.DisplayName);
            first ??= entry;
            if (!exists) { firstNew ??= entry; added++; }
        }
        return new(firstNew ?? first!, added);
    }

    // Offline sources stay removable, and keep their last known package names until the folder returns.
    public void RememberOffline(string path, IEnumerable<(string Relative, string DisplayName)> names)
    {
        string root = Canonical(path);
        if (Paths.Equals(root, BuiltIn)) return;
        if (!external.Contains(root, Paths)) external.Add(root);
        foreach (var (relative, display) in names)
        {
            if (relative != ".") ValidateName(relative);
            var directory = relative == "." ? root : GamePath.GetContainedPath(root, relative);
            if (!packages.Exists(p => Paths.Equals(p.Directory, directory))) Register(root, directory, display);
        }
    }

    internal void Remove(string path)
    {
        external.RemoveAll(s => Paths.Equals(path, s)); packages.RemoveAll(p => Paths.Equals(path, p.Source));
    }

    internal void RefreshDisplayName(string id, string display)
    {
        int index = packages.FindIndex(p => Paths.Equals(p.Language, id));
        if (index >= 0) packages[index] = packages[index] with { DisplayName = display };
    }

    internal string ResolveDirectory(string language)
    {
        ValidateName(language);
        // Raw VFS consumers may mount just translations/<id>/files, with no manifest or TranslationSession.
        return Find(language)?.Directory ?? Identify(BuiltIn).Packages.FirstOrDefault(p => Paths.Equals(Path.GetFileName(p), language))
            ?? GamePath.GetContainedPath(BuiltIn, language);
    }

    private AvailableLanguage Register(string? source, string path, string display)
    {
        int index = packages.FindIndex(p => Paths.Equals(p.Directory, path));
        if (index >= 0) return packages[index] = packages[index] with { DisplayName = display };
        string name = Path.GetFileName(path), id = name;
        ValidateName(name);
        for (int n = 2; Find(id) is not null; n++) id = $"{name}#{n}";
        if (source is not null && !external.Contains(source, Paths)) external.Add(source);
        var entry = new AvailableLanguage(id, display, source, path);
        int before = source is null ? packages.FindIndex(p => p.Source != null) : -1;
        if (before < 0) packages.Add(entry); else packages.Insert(before, entry);
        return entry;
    }
    private static void ValidateName(string language)
    {
        if (string.IsNullOrWhiteSpace(language) || language is "." or ".." || language.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
            throw new ArgumentException("Language must be a single directory name.", nameof(language));
    }
    public static bool IsSourceError(Exception e) => e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or ArgumentException;
}
