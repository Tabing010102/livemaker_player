using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Immutable after publication. Multiple legitimate translations remain searchable in either direction.</summary>
internal sealed class VariableTranslationIndex
{
    private readonly Dictionary<string, List<string>> forward = new(StringComparer.Ordinal), reverse = new(StringComparer.Ordinal);
    private static string Normalize(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    private void Pair(string source, string translated)
    {
        source = Normalize(source); translated = Normalize(translated);
        if (source == translated) return;
        Add(forward, source, translated); Add(reverse, translated, source);
        static void Add(Dictionary<string, List<string>> map, string key, string value)
        {
            if (!map.TryGetValue(key, out var list)) map.Add(key, list = []);
            if (!list.Contains(value, StringComparer.Ordinal)) list.Add(value);
        }
    }
    internal (string? Original, string? Translation) Counterpart(string current)
    {
        var key = Normalize(current);
        return (reverse.GetValueOrDefault(key)?.FirstOrDefault(), forward.GetValueOrDefault(key)?.FirstOrDefault());
    }
    internal bool Matches(string current, string query, VarText mode)
    {
        var key = Normalize(current);
        bool Contains(string s) => s.Contains(query, StringComparison.OrdinalIgnoreCase);
        bool Side(Dictionary<string, List<string>> map) => map.TryGetValue(key, out var values) ? values.Any(Contains) : Contains(key);
        return mode switch { VarText.Current => Contains(current), VarText.Original => Side(reverse), VarText.Translation => Side(forward), _ => Contains(key) || Side(reverse) || Side(forward) };
    }

    // Only called for validated page entries. PR_TEXT and Cinema are literal, including any braces.
    internal static string VisiblePage(string message)
    {
        var plain = new StringBuilder(); bool ruby = false;
        for (int i = 0; i < message.Length; i++)
        {
            if (message[i] == '\\' && i + 1 < message.Length) { if (!ruby) plain.Append(message[i + 1]); i++; }
            else if (message.AsSpan(i).StartsWith("{{LV:", StringComparison.Ordinal) && message.IndexOf("}}", i + 5, StringComparison.Ordinal) is var end && end >= 0)
            {
                var token = message.AsSpan(i + 5, end - i - 5);
                if (token.StartsWith("Ruby:", StringComparison.Ordinal)) ruby = true;
                else if (token.StartsWith("EndRuby:", StringComparison.Ordinal)) ruby = false;
                i = end + 1;
            }
            else if (!ruby) plain.Append(message[i]);
        }
        return plain.ToString();
    }

    internal static VariableTranslationIndex Build(string gamePath, Encoding encoding, TranslationPackage package, byte[]? activeNameTable,
        Action<int> progress, CancellationToken cancel, string? packageDirectory = null)
    {
        using var source = GameFileSystem.Open(gamePath, encoding: encoding);
        var codec = new LmEncoding(encoding);
        var result = new VariableTranslationIndex();
        var names = source.Resolve(package.Manifest.NameTablePath) is { } nameFile ?
            NameTable.Parse(codec.DecodeText(source.ReadView(nameFile).Span), package.Manifest.NameTablePath) : null;
        var nameTranslations = new NameTranslationMap(); int done = 0;
        var literals = package.Literals is { HasChanges: true } changed ? changed : null;
        // Both mounts belong to this worker. An offline package can already contain the right operand;
        // a hand-written files/ override can just as legitimately contain something completely different.
        using var mounted = literals is not null && packageDirectory is not null && Directory.Exists(Path.Combine(packageDirectory, "files"))
            ? GameFileSystem.Open(gamePath, Path.GetFileName(packageDirectory), encoding: encoding, translationsDirectory: Path.GetDirectoryName(packageDirectory)) : null;
        var originalScripts = new VfsScriptSource(source, codec);
        var physicalScripts = mounted is null ? null : new VfsScriptSource(mounted, codec);
        var resources = literals is null ? null : LiteralResources.FromGame(mounted ?? source, encoding);
        var paths = package.Catalogs.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Apply finds literals by current source and use. A script need not have a page catalog or an old occurrence.
        if (literals is not null) paths.UnionWith(VfsScriptSource.EnumeratePaths(source).Select(p => p.Replace('\\', '/')));
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            cancel.ThrowIfCancellationRequested();
            progress(100 * done++ / paths.Count);
            var catalog = package.Catalogs.GetValueOrDefault(path);
            if (source.Resolve(path) is not { } file) continue;
            TranslationCatalog original; LocalizationReport validation;
            if (path.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase))
            {
                if (literals is null && catalog is not { Entries.Count: > 0 }) continue;
                var script = originalScripts.Load(path); originalScripts.ClearCache();
                if (literals is not null)
                {
                    var physical = mounted?.Resolve(path)?.Layer == GameFileLayer.Translation ? physicalScripts!.Load(path) : null;
                    physicalScripts?.ClearCache();
                    foreach (var (from, to) in literals.AppliedPairs(script, path, resources!, physical)) result.Pair(from, to);
                }
                if (catalog is not { Entries.Count: > 0 }) continue;
                original = ScriptLocalization.Export(script, path, names);
                validation = ScriptLocalization.Apply(script, path, catalog, nameTranslations);
            }
            else if (path.EndsWith(".lcm", StringComparison.OrdinalIgnoreCase) && catalog is { Entries.Count: > 0 })
            {
                var cinema = LcmReader.Read(source.ReadView(file), encoding);
                original = CinemaLocalization.Export(cinema, path); validation = CinemaLocalization.Apply(cinema, path, catalog);
            }
            else continue;
            if (validation.Accepted == 0) continue;
            var rejected = validation.Diagnostics.Where(d => d.Code == "entry-rejected").Select(d => d.Entry).ToHashSet();
            var originals = original.Metadata.Entries.Select((a, i) => (Key: (a.CommandIndex, a.PageIndex, a.Slot, a.Kind), original.Entries[i].Message)).ToDictionary();
            for (int i = 0; i < catalog.Entries.Count; i++)
            {
                var a = catalog.Metadata.Entries[i];
                if (rejected.Contains(i) || !originals.TryGetValue((a.CommandIndex, a.PageIndex, a.Slot, a.Kind), out var from)) continue;
                var to = catalog.Entries[i].Message;
                result.Pair(a.Kind == "page" ? VisiblePage(from) : from, a.Kind == "page" ? VisiblePage(to) : VnttEntry.RestoreLineEndings(from, to));
            }
        }
        if (names is not null && activeNameTable is not null)
        {
            using var input = new MemoryStream(activeNameTable);
            var translated = NameTable.Parse(new LmEncoding(encoding).ReadText(input));
            foreach (var (image, name) in names.Items) if (translated.Resolve(image) is { } to) result.Pair(name, to);
        }
        else foreach (var (from, to) in nameTranslations.Resolve(new())) result.Pair(from, to);
        progress(100); return result;
    }
}

internal sealed partial class VariableInspector
{
    private sealed class IndexJob
    {
        private readonly CancellationTokenSource stop = new();
        public int Progress;
        public Task<VariableTranslationIndex> Work { get; }
        public IndexJob(string game, Encoding encoding, TranslationPackage package, byte[]? names, string? packageDirectory)
        {
            var token = stop.Token;
            Work = Task.Run(() => VariableTranslationIndex.Build(game, encoding, package, names, p => Volatile.Write(ref Progress, p), token, packageDirectory), token);
        }
        public void Cancel() { stop.Cancel(); stop.Dispose(); }
    }
    internal TranslationPackage? Package { get; set; }
    private TranslationPackage? indexing;
    private IndexJob? translationJob;
    private VariableTranslationIndex? textIndex;
    private string? indexError;
    private bool UpdateIndex()
    {
        bool changed = !ReferenceEquals(indexing, Package);
        if (changed)
        {
            translationJob?.Cancel(); translationJob = null; textIndex = null; indexError = null; indexing = Package;
            if (indexing is not null && vm.Files is { } files)
            {
                var names = files.Resolve(indexing.Manifest.NameTablePath) is { Layer: GameFileLayer.Translation } resolved ? files.ReadAllBytes(resolved) : null;
                translationJob = new(files.Archive?.Path ?? files.GameDirectory, vm.Expressions.Encoding.GameEncoding, indexing, names, Path.GetDirectoryName(files.TranslationFilesDirectory));
            }
        }
        if (translationJob is { Work.IsCompleted: true } job)
        {
            if (job.Work.IsCompletedSuccessfully) textIndex = job.Work.Result; else indexError = job.Work.Exception?.GetBaseException().Message;
            job.Cancel(); translationJob = null; changed = true;
        }
        return changed;
    }
}
