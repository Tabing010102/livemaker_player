using LiveMaker.Core.Archive;

namespace LiveMaker.Core.Localization;

/// <summary>Writers use the split layout. A reader chooses one layout for the entire package.</summary>
internal sealed record TranslationLayout(string Root, bool Split = true)
{
    internal const string Sidecar = ".vntt.meta.json";
    internal static TranslationLayout Read(string root) => new(root, Directory.Exists(Path.Combine(root, "translate")));
    internal string Data(string path) => GamePath.GetContainedPath(Root, Split ? "translate/" + path : path);
    internal string Meta(string path) => GamePath.GetContainedPath(Root, Split ? "meta/" + path : path);
    // Probe for presence only. Actual reads go through the containment/link check for that file.
    internal bool HasData(string path) => File.Exists(Path.Combine(Root, Split ? "translate" : "", path));
    internal bool HasMeta(string path) => Path.Exists(Path.Combine(Root, Split ? "meta" : "", path));

    // Look for actual message files, not just a directory named scripts (meta/scripts also exists).
    internal bool HasMessages() => HasData(LiteralCatalog.DataFile) || HasData(VariableNameCatalog.DataFile) ||
        Files(Data("scripts")).Any(p => p.EndsWith(".lsb.json", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".lcm.json", StringComparison.OrdinalIgnoreCase));

    internal IEnumerable<string> ScriptStems()
    {
        string data = Data("scripts"), meta = Meta("scripts");
        var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Files(data))
        {
            bool sidecar = file.EndsWith(Sidecar, StringComparison.OrdinalIgnoreCase);
            if ((!sidecar || !Split) && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) Add(data, file, sidecar ? Sidecar.Length : 5);
        }
        if (Split)
            foreach (var file in Files(meta))
                if (file.EndsWith(Sidecar, StringComparison.OrdinalIgnoreCase)) Add(meta, file, Sidecar.Length);
        return stems.Order(StringComparer.Ordinal);

        void Add(string directory, string file, int suffix) => stems.Add(ScriptLocalization.NormalizePath(Path.GetRelativePath(directory, file)[..^suffix]));
    }

    private static IEnumerable<string> Files(string directory) => Directory.Exists(directory)
        ? Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }) : [];
}
