using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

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
    public int CacheHits { get; private set; }
    public int FilesRead { get; private set; }

    public static SystemFontCatalog ScanSystem(string? cachePath = null)
    {
        string[] directories = OperatingSystem.IsWindows()
            ? [Environment.GetFolderPath(Environment.SpecialFolder.Fonts), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft/Windows/Fonts")]
            : ["/usr/share/fonts", "/usr/local/share/fonts", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/fonts"), "/System/Library/Fonts", "/Library/Fonts"];
        return ScanDirectories(directories, cachePath);
    }

    public static SystemFontCatalog ScanDirectories(IEnumerable<string> directories, string? cachePath = null)
    {
        var catalog = new SystemFontCatalog();
        FontIndex? previous = null;
        if (cachePath is not null && File.Exists(cachePath))
            try { previous = JsonSerializer.Deserialize(File.ReadAllText(cachePath), FontIndexJsonContext.Default.FontIndex); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { catalog.Diagnostics.Add($"Font index: {e.Message}"); }
        var old = previous is { Version: 2, Files: not null } ? previous.Files : new Dictionary<string, FontIndexEntry>();
        var updated = new Dictionary<string, FontIndexEntry>(StringComparer.Ordinal);
        foreach (string directory in directories.Where(Directory.Exists))
            foreach (string path in Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Order(StringComparer.Ordinal))
                if (Path.GetExtension(path).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc")
                {
                    try
                    {
                        var file = new FileInfo(path);
                        FontIndexEntry entry;
                        if (old.TryGetValue(path, out var cached) && cached.Length == file.Length && cached.LastWriteTicks == file.LastWriteTimeUtc.Ticks && cached.Faces is not null)
                        { entry = cached; catalog.CacheHits++; }
                        else { using var stream = File.OpenRead(path); entry = new(file.Length, file.LastWriteTimeUtc.Ticks, TtcSplitter.Faces(stream).ToArray()); catalog.FilesRead++; }
                        foreach (var face in entry.Faces) catalog.AddFace(path, face);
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
                File.WriteAllText(temporary, JsonSerializer.Serialize(new FontIndex(2, updated), FontIndexJsonContext.Default.FontIndex));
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
            foreach (var face in TtcSplitter.Faces(stream))
                AddFace(path, face);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or ArgumentException)
        { Diagnostics.Add($"{path}: {e.Message}"); }
    }
    private void AddFace(string path, FontFaceInfo face)
    {
        var entry = new SystemFontFace(path, face);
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
[JsonSerializable(typeof(FontIndex))]
internal sealed partial class FontIndexJsonContext : JsonSerializerContext;
