using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveMaker.Media.Text;

public sealed record SystemFontFace
{
    public string Path { get => Asset.Path; init => Asset = new(value); }
    public FontFaceInfo Face { get; init; }
    internal FontAsset Asset { get; private init; }
    public SystemFontFace(string Path, FontFaceInfo Face) : this(new FontAsset(Path), Face) { }
    internal SystemFontFace(FontAsset asset, FontFaceInfo face) { Asset = asset; Face = face; }
    public void Deconstruct(out string path, out FontFaceInfo face) { path = Path; face = Face; }
    /// <summary>Explicit standalone sfnt export. Rendering and metrics read the original view instead.</summary>
    public byte[] Load() { using var view = new FontView(Asset); return TtcSplitter.Extract(view.Bytes, Face.Index); }
}

/// <summary>Indexes all Unicode family/full/PostScript names, including every TTC face.</summary>
public sealed class SystemFontCatalog
{
    private readonly Dictionary<string, List<SystemFontFace>> names = new(StringComparer.OrdinalIgnoreCase);
    private sealed record Registration(FontAsset Asset, FontIndexEntry Index, bool Private);
    private readonly List<Registration> registrations = [];
    private readonly HashSet<string> paths = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    internal long ManagedBytes { get; private set; }
    public List<string> Diagnostics { get; } = [];
    public IEnumerable<SystemFontFace> Faces => names.Values.SelectMany(v => v).Distinct();
    internal string[] FilePaths() => registrations.Where(r => r.Asset.Buffer is null).Select(r => r.Asset.Path).ToArray();
    public int CacheHits { get; private set; }
    public int FilesRead { get; private set; }

    public static SystemFontCatalog ScanSystem(string? cachePath = null)
    {
        string user = OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft/Windows/Fonts")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), OperatingSystem.IsMacOS() ? "Library/Fonts" : ".local/share/fonts");
        string[] directories = OperatingSystem.IsWindows() ? [Environment.GetFolderPath(Environment.SpecialFolder.Fonts), user]
            : OperatingSystem.IsMacOS() ? ["/System/Library/Fonts", "/Library/Fonts", user] : ["/usr/share/fonts", "/usr/local/share/fonts", user];
        return ScanDirectories(directories, cachePath, directory => directory == user);
    }

    public static SystemFontCatalog ScanDirectories(IEnumerable<string> directories, string? cachePath = null) => ScanDirectories(directories, cachePath, _ => true);

    private static SystemFontCatalog ScanDirectories(IEnumerable<string> directories, string? cachePath, Func<string, bool> isPrivate)
    {
        var catalog = new SystemFontCatalog();
        FontIndex? previous = null;
        if (cachePath is not null && File.Exists(cachePath))
            try { previous = JsonSerializer.Deserialize(File.ReadAllText(cachePath), FontIndexJsonContext.Default.FontIndex); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { catalog.Diagnostics.Add($"Font index: {e.Message}"); }
        var old = previous is { Version: 1, Files: not null } ? previous.Files : new Dictionary<string, FontIndexEntry>();
        var updated = new Dictionary<string, FontIndexEntry>(StringComparer.Ordinal);
        foreach (string directory in directories.Where(Directory.Exists))
            foreach (string path in Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Order(StringComparer.Ordinal))
                if (Path.GetExtension(path).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc")
                {
                    try
                    {
                        var file = new FileInfo(path);
                        FontIndexEntry entry;
                        if (old.TryGetValue(path, out var cached) && cached is { Faces: not null } &&
                            cached.Length == file.Length && cached.LastWriteTicks == file.LastWriteTimeUtc.Ticks &&
                            cached.Faces.All(face => face is { Names: not null, FamilyNames: not null }))
                        { entry = cached; catalog.CacheHits++; }
                        else { using var stream = File.OpenRead(path); entry = new(file.Length, file.LastWriteTimeUtc.Ticks, TtcSplitter.Faces(stream).ToArray()); catalog.FilesRead++; }
                        catalog.RegisterFile(path, entry, isPrivate(directory));
                        updated[path] = entry;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or ArgumentException)
                    { catalog.Diagnostics.Add($"{path}: {e.Message}"); }
                }
        if (cachePath is not null && (catalog.FilesRead > 0 || old.Count != updated.Count))
        {
            string temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(cachePath))!);
                File.WriteAllText(temporary, JsonSerializer.Serialize(new FontIndex(1, updated), FontIndexJsonContext.Default.FontIndex));
                File.Move(temporary, cachePath, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { catalog.Diagnostics.Add($"Font index: {e.Message}"); }
            finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        return catalog;
    }

    public void AddFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            RegisterFile(path, new(stream.Length, File.GetLastWriteTimeUtc(path).Ticks, TtcSplitter.Faces(stream).ToArray()), isPrivate: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or ArgumentException)
        { Diagnostics.Add($"{path}: {e.Message}"); }
    }
    /// <summary>Register a TTF/OTF/TTC archive entry or other non-file asset. The caller may reuse
    /// its input immediately: the catalog owns one pinned snapshot shared by all faces and systems.</summary>
    public void AddMemory(ReadOnlySpan<byte> bytes)
    {
        var asset = FontAsset.Snapshot(bytes);
        var faces = TtcSplitter.Faces(asset.Buffer!).ToArray();
        Register(new(asset, new(bytes.Length, 0, faces), false)); ManagedBytes += bytes.Length;
    }

    private void RegisterFile(string path, FontIndexEntry info, bool isPrivate)
    {
        path = Path.GetFullPath(path);
        if (paths.Add(path)) Register(new(new(path), info, isPrivate));
    }
    private void Register(Registration registration)
    {
        registrations.Add(registration);
        foreach (var face in registration.Index.Faces) AddFace(registration.Asset, face);
    }

    // Preserve the original insertion order, including ties for names shared by multiple files.
    // Explicit private registrations are refreshed even if the replacement preserved size/mtime.
    internal void RefreshFiles()
    {
        bool changed = false;
        for (int i = 0; i < registrations.Count; i++)
        {
            var r = registrations[i]; if (r.Asset.Buffer is not null) continue;
            FontIndexEntry index;
            try
            {
                var info = new FileInfo(r.Asset.Path);
                if (!r.Private && info.Exists && info.Length == r.Index.Length && info.LastWriteTimeUtc.Ticks == r.Index.LastWriteTicks) continue;
                using var stream = File.OpenRead(info.FullName);
                index = new(stream.Length, info.LastWriteTimeUtc.Ticks, TtcSplitter.Faces(stream).ToArray());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or ArgumentException)
            { Diagnostics.Add($"{r.Asset.Path}: {e.Message}"); index = new(-1, 0, []); }
            registrations[i] = r with { Index = index }; changed = true;
        }
        if (!changed) return;
        names.Clear();
        foreach (var r in registrations) foreach (var face in r.Index.Faces) AddFace(r.Asset, face);
    }

    private void AddFace(FontAsset asset, FontFaceInfo face)
    {
        var entry = new SystemFontFace(asset, face);
        foreach (string name in face.Names)
        {
            string key = Normalize(name);
            if (!names.TryGetValue(key, out var list)) names.Add(key, list = []);
            list.Add(entry);
        }
    }

    public SystemFontFace? Find(string name, bool bold = false, bool italic = false) => names.TryGetValue(Normalize(name), out var list)
        ? list.OrderBy(f => (f.Face.Bold == bold ? 0 : 2) + (f.Face.Italic == italic ? 0 : 1))
            .ThenBy(f => !f.Face.Bold && !f.Face.Italic ? Math.Abs(f.Face.Weight - 400) : 0).First() : null;

    private static string Normalize(string value) => value.Normalize(NormalizationForm.FormKC).Replace(" ", "", StringComparison.Ordinal).TrimStart('@');
}

internal sealed record FontIndex(int Version, Dictionary<string, FontIndexEntry> Files);
internal sealed record FontIndexEntry(long Length, long LastWriteTicks, FontFaceInfo[] Faces);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FontIndex))]
internal sealed partial class FontIndexJsonContext : JsonSerializerContext;
