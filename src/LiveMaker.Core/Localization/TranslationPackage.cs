using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;

namespace LiveMaker.Core.Localization;

/// <summary>A loaded translations/lang directory. Call Apply once when an original script is loaded by the VM.</summary>
public sealed class TranslationPackage
{
    private readonly Dictionary<string, TranslationCatalog> catalogs = new(StringComparer.OrdinalIgnoreCase);
    private TranslationPackage(TranslationManifest manifest) => Manifest = manifest;
    public TranslationManifest Manifest { get; }
    public LocalizationReport LoadReport { get; } = new();
    public IReadOnlyDictionary<string, TranslationCatalog> Catalogs => catalogs;
    public LiteralCatalog? Literals { get; private set; }
    public VariableNameCatalog? Variables { get; private set; }

    internal static TranslationManifest ReadManifest(string languageDirectory)
    {
        var manifest = LocalizationJson.Read(GamePath.GetContainedPath(languageDirectory, "manifest.json"), LocalizationJson.Context.TranslationManifest);
        if (manifest.FormatVersion != 1 || string.IsNullOrWhiteSpace(manifest.Language) || string.IsNullOrWhiteSpace(manifest.DisplayName)
            || manifest.Fonts is null || manifest.Fonts.Any(string.IsNullOrWhiteSpace) || string.IsNullOrWhiteSpace(manifest.NameTablePath))
            throw new InvalidDataException("Unsupported or incomplete translation manifest.");
        _ = GamePath.Normalize(manifest.NameTablePath);
        foreach (var slide in manifest.Splash ?? [])
            if (slide is null || string.IsNullOrWhiteSpace(slide.Image) || GamePath.Normalize(slide.Image).Length == 0)
                throw new InvalidDataException("A splash image needs a relative game path.");
        return manifest;
    }

    public static TranslationPackage Load(string languageDirectory, ISurveyFileSource? source = null, Encoding? encoding = null)
    {
        var package = new TranslationPackage(ReadManifest(languageDirectory));
        package.LoadRootCatalogs(languageDirectory, source, encoding);
        if (source is not null) package.ResolveNameTablePath(languageDirectory, source);
        var scripts = GamePath.GetContainedPath(languageDirectory, "scripts");
        if (!Directory.Exists(scripts)) return package;
        var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = EnumerateFiles(scripts).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var metaPath in files.Where(p => p.EndsWith(".vntt.meta.json", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            try
            {
                var meta = LocalizationJson.Read(metaPath, LocalizationJson.Context.TranslationMetadata);
                var jsonPath = metaPath[..^".vntt.meta.json".Length] + ".json";
                jsonPath = GamePath.GetContainedPath(scripts, Path.GetRelativePath(scripts, jsonPath));
                var entries = LocalizationJson.Read(jsonPath, LocalizationJson.Context.ListVnttEntry);
                ValidateCatalog(meta, entries);
                var key = ScriptLocalization.NormalizePath(meta.Script);
                if (duplicates.Contains(key) || !package.catalogs.TryAdd(key, new(entries, meta)))
                {
                    duplicates.Add(key);
                    package.catalogs.Remove(key);
                    package.LoadReport.Warn("duplicate-catalog", key, null, "Multiple catalogs identify this resource; all were skipped.");
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or InvalidDataException)
            {
                package.LoadReport.Warn("catalog-load", Path.GetRelativePath(scripts, metaPath), null, ex.Message);
            }
        }
        foreach (var jsonPath in files.Where(p => p.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".vntt.meta.json", StringComparison.OrdinalIgnoreCase)))
            if (!files.Contains(jsonPath[..^5] + ".vntt.meta.json"))
                package.LoadReport.Warn("catalog-load", Path.GetRelativePath(scripts, jsonPath), null, "Missing anchor metadata.");
        return package;
    }

    private void ResolveNameTablePath(string directory, ISurveyFileSource source)
    {
        var path = Manifest.NameTablePath;
        if (ScriptLocalization.SamePath(path, NameTable.DefaultPath) || Exists(path)) return;
        bool fallback = Exists(NameTable.DefaultPath);
        LoadReport.Warn("name-table-path", path, null, fallback ? $"Name table not found; using {NameTable.DefaultPath}." : "Name table not found; no name-table replacement will be installed.");
        if (fallback) Manifest.NameTablePath = NameTable.DefaultPath;

        bool Exists(string name)
        {
            if (File.Exists(GamePath.GetContainedPath(directory, "files/" + name))) return true;
            using var input = source.TryOpenResource(name);
            return input is not null;
        }
    }

    private void LoadRootCatalogs(string directory, ISurveyFileSource? source, Encoding? encoding)
    {
        // Only missing sidecars request a scan. Share one read of every script when both need recovery.
        bool NeedsMetadata(string data, string meta) => File.Exists(Path.Combine(directory, data)) && !File.Exists(Path.Combine(directory, meta));
        bool needLiterals = NeedsMetadata(LiteralCatalog.DataFile, LiteralCatalog.MetaFile), needVariables = NeedsMetadata(VariableNameCatalog.DataFile, VariableNameCatalog.MetaFile);
        var rebuilt = source is null || encoding is null ? null : new Lazy<(LiteralCatalog? Literals, VariableNameCatalog? Variables)>(
            () => LocalizationWorkspace.ScanCatalogs(source, encoding, new(), needLiterals, needVariables));
        Literals = ReadRoot(LiteralCatalog.DataFile, LiteralCatalog.MetaFile, LocalizationJson.Context.LiteralMetadata,
            () => rebuilt?.Value.Literals?.Metadata, m => m.Entries.Count, (m, entries) => new LiteralCatalog(m, entries));
        Variables = ReadRoot(VariableNameCatalog.DataFile, VariableNameCatalog.MetaFile, LocalizationJson.Context.VariableNameMetadata,
            () => rebuilt?.Value.Variables?.Metadata, m => m.Entries.Count, (m, entries) => new VariableNameCatalog(m, entries, LoadReport));

        T? ReadRoot<T, TMeta>(string dataFile, string metaFile, JsonTypeInfo<TMeta> type, Func<TMeta?> rebuild,
            Func<TMeta, int> count, Func<TMeta, List<VnttEntry>, T> bind) where T : class where TMeta : class
        {
            try
            {
                var data = GamePath.GetContainedPath(directory, dataFile);
                var meta = GamePath.GetContainedPath(directory, metaFile);
                if (!File.Exists(data) && (dataFile == VariableNameCatalog.DataFile || !File.Exists(meta))) return null;
                var entries = LocalizationJson.Read(data, LocalizationJson.Context.ListVnttEntry);
                if (File.Exists(meta)) return bind(LocalizationJson.Read(meta, type), entries);
                var metadata = rebuild() ?? throw new InvalidDataException($"Missing {metaFile}; supply the original game to reconstruct its entries.");
                int expected = count(metadata);
                if (expected != entries.Count)
                {
                    LoadReport.Rejected += Math.Max(expected, entries.Count);
                    throw new InvalidDataException($"Missing {metaFile}: the current game exports {expected} entries, but {dataFile} has {entries.Count}. Cannot align by order; catalog skipped.");
                }
                var catalog = bind(metadata, entries);
                LoadReport.Warn("catalog-rebuilt", dataFile, null, $"Missing {metaFile}: reconstructed {entries.Count} anchors from the current game in export order.");
                return catalog;
            }
            catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or InvalidDataException or NotSupportedException)
            { LoadReport.Warn("catalog-load", dataFile, null, ex.Message); return null; }
        }
    }

    public LocalizationReport Apply(LsbScript script, string path, NameTranslationMap? names = null, LocalizationReport? report = null, LiteralResources? resources = null)
    {
        var reference = ScriptLocalization.NormalizePath(GamePath.ParseReference(path).Path);
        report ??= new();
        var changes = resources is null ? null : Literals?.Prepare(script, reference, resources, report);
        if (resources is null && Literals is { Entries.Count: > 0 })
            report.Warn("literal-resources", reference, null, "Supply the current VFS resource names to apply the literal catalog.");
        if (catalogs.TryGetValue(reference, out var catalog)) ScriptLocalization.Apply(script, reference, catalog, names, report);
        if (changes is { Count: > 0 })
        {
            foreach (var (value, message) in changes) value.Text = message;
            script.Format = LsbFileFormat.Utf8;
        }
        return report;
    }

    public LocalizationReport Apply(CinemaDocument cinema, string path, LocalizationReport? report = null) =>
        catalogs.TryGetValue(ScriptLocalization.NormalizePath(path), out var catalog)
            ? CinemaLocalization.Apply(cinema, path, catalog, report) : report ?? new();

    /// <summary>Builds a BOM-marked UTF-8 name-table override without writing to disk. Validates source anchors first.</summary>
    public byte[]? CreateNameTableOverride(ISurveyFileSource source, System.Text.Encoding encoding, LocalizationReport? report = null)
    {
        report ??= new();
        var table = NameTable.Load(source, encoding, Manifest.NameTablePath);
        if (table is null) return null;
        var names = new NameTranslationMap();
        foreach (var (path, catalog) in catalogs.Where(c => c.Key.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)))
        {
            using var input = source.TryOpenResource(path);
            if (input is null) { report.Warn("source-missing", path, null, "Cannot validate name translations."); continue; }
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            ScriptLocalization.Apply(LsbScript.Read(buffer.ToArray(), encoding), path, catalog, names, report);
        }
        return [0xef, 0xbb, 0xbf, .. LsbExtendedFormat.Utf8.GetBytes(table.Translate(names.Resolve(report)))];
    }

    public static void WriteCatalog(string languageDirectory, TranslationCatalog catalog)
    {
        var stem = "scripts/" + ScriptLocalization.NormalizePath(catalog.Metadata.Script);
        LocalizationJson.Write(GamePath.GetContainedPath(languageDirectory, stem + ".json"), catalog.Entries, LocalizationJson.Context.ListVnttEntry);
        LocalizationJson.Write(GamePath.GetContainedPath(languageDirectory, stem + ".vntt.meta.json"), catalog.Metadata, LocalizationJson.Context.TranslationMetadata);
    }

    private static void ValidateCatalog(TranslationMetadata meta, List<VnttEntry> entries)
    {
        if (meta.FormatVersion != 1 || string.IsNullOrEmpty(meta.Script) || meta.Entries is null
            || meta.Entries.Any(a => a is null || a.Script is null || a.Kind is null || a.Slot is null || a.OriginalHash is null
                || a.NameKeys is null || a.OriginalNames is null || a.NameKeys.Any(n => n is null) || a.OriginalNames.Any(n => n is null))
            || entries.Any(e => e is null || e.Message is null || e.Names?.Any(n => n is null) == true))
            throw new InvalidDataException("Incomplete catalog metadata or entries.");
    }

    private static IEnumerable<string> EnumerateFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
            yield return file;
        }
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
            foreach (var file in EnumerateFiles(child)) yield return file;
        }
    }
}
