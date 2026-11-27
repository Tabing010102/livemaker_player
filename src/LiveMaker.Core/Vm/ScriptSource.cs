using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Vm;

public interface IScriptSource { LsbScript Load(string path); }
public sealed class VfsScriptSource(GameFileSystem files, LmEncoding encoding, bool deferText = false, bool trackContent = false) : IScriptSource
{
    private readonly Dictionary<string, LsbScript> cache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Allows runtime translation to transform a freshly loaded script before it is cached.</summary>
    public Func<string, LsbScript, LsbScript>? Transform { get; set; }
    public IReadOnlyDictionary<string, LsbScript> CachedScripts => cache;
    internal Dictionary<string, string> SourceHashes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public void ClearCache() { cache.Clear(); SourceHashes.Clear(); }
    public static IEnumerable<string> EnumeratePaths(GameFileSystem files)
    {
        var names = files.Archive?.ActiveEntries.Select(e => e.Name) ?? [];
        names = names.Concat(Directory.EnumerateFiles(files.GameDirectory, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(files.GameDirectory, p)).Where(p => !p.StartsWith("translations" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
        return names.Where(p => Path.GetExtension(p).Equals(".lsb", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(p).Equals(".lsc", StringComparison.OrdinalIgnoreCase))
            .Select(p => GamePath.ParseReference(p).Path).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal);
    }
    public LsbScript Load(string path)
    {
        path = GamePath.ParseReference(path).Path;
        if (!cache.TryGetValue(path, out var script))
        {
            var resolved = files.Resolve(path) ?? throw new FileNotFoundException("Script not found.", path);
            var bytes = files.ReadView(resolved);
            script = resolved.Path.EndsWith(".lsc", StringComparison.OrdinalIgnoreCase)
                ? LscReader.Read(bytes, encoding, files.Exists("live.lpr") ? LprProject.Read(files.ReadAllBytes("live.lpr"), encoding) : null)
                : LsbScript.Read(bytes, encoding.GameEncoding, deferText);
            if (trackContent) SourceHashes[path] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes.Span));
            script = Transform?.Invoke(path, script) ?? script;
            cache.Add(path, script);
        }
        return script;
    }
}
public sealed class MemoryScriptSource : IScriptSource
{
    private readonly Dictionary<string, LsbScript> scripts = new(StringComparer.OrdinalIgnoreCase);
    public void Add(string path, LsbScript script) => scripts[GamePath.ParseReference(path).Path] = script;
    public LsbScript Load(string path) => scripts.GetValueOrDefault(GamePath.ParseReference(path).Path)
        ?? throw new FileNotFoundException("Script not found.", path);
}
