using System.Text;

namespace LiveMaker.Media.Text;

public sealed record SystemFontFace(string Path, FontFaceInfo Face)
{
    public byte[] Load() => TtcSplitter.Extract(File.ReadAllBytes(Path), Face.Index);
}

/// <summary>Indexes all Unicode family/full/PostScript names, including every TTC face.</summary>
public sealed class SystemFontCatalog
{
    private readonly Dictionary<string, List<SystemFontFace>> names = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Diagnostics { get; } = [];
    public IEnumerable<SystemFontFace> Faces => names.Values.SelectMany(v => v).Distinct();

    public static SystemFontCatalog ScanSystem()
    {
        string[] directories = OperatingSystem.IsWindows()
            ? [Environment.GetFolderPath(Environment.SpecialFolder.Fonts), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft/Windows/Fonts")]
            : ["/usr/share/fonts", "/usr/local/share/fonts", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/fonts"), "/System/Library/Fonts", "/Library/Fonts"];
        var catalog = new SystemFontCatalog();
        foreach (string directory in directories.Where(Directory.Exists))
            foreach (string path in Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Order(StringComparer.Ordinal))
                if (Path.GetExtension(path).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc")
                    catalog.AddFile(path);
        return catalog;
    }

    public void AddFile(string path)
    {
        try
        {
            foreach (var face in TtcSplitter.Faces(File.ReadAllBytes(path)))
            {
                var entry = new SystemFontFace(path, face);
                foreach (string name in face.Names)
                {
                    string key = Normalize(name);
                    if (!names.TryGetValue(key, out var list)) names.Add(key, list = []);
                    list.Add(entry);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or ArgumentException)
        { Diagnostics.Add($"{path}: {e.Message}"); }
    }

    public SystemFontFace? Find(string name, bool bold = false, bool italic = false) => names.TryGetValue(Normalize(name), out var list)
        ? list.OrderBy(f => (f.Face.Bold == bold ? 0 : 2) + (f.Face.Italic == italic ? 0 : 1)).First() : null;

    private static string Normalize(string value) => value.Normalize(NormalizationForm.FormKC).Replace(" ", "", StringComparison.Ordinal).TrimStart('@');
}
