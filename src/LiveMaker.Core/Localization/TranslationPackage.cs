using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Text;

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
        string path = GamePath.GetContainedPath(languageDirectory, "manifest.json");
        if (!File.Exists(path) && (TranslationLayout.Read(languageDirectory).HasMessages() || File.Exists(Path.Combine(languageDirectory, "assets.json")) ||
            Directory.Exists(Path.Combine(languageDirectory, "files"))))
        {
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(languageDirectory)));
            return new() { Language = name, DisplayName = name };
        }
        var manifest = LocalizationJson.Read(path, LocalizationJson.Context.TranslationManifest);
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
        if (source is not null) package.ResolveNameTablePath(languageDirectory, source);
        package.LoadCatalogs(TranslationLayout.Read(languageDirectory), source, encoding ?? LmEncoding.Cp932);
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

    private void LoadCatalogs(TranslationLayout layout, ISurveyFileSource? source, Encoding encoding)
    {
        bool NeedsMetadata(string data, string meta) => layout.HasData(data) && !layout.HasMeta(meta);
        bool needLiterals = NeedsMetadata(LiteralCatalog.DataFile, LiteralCatalog.MetaFile), needVariables = NeedsMetadata(VariableNameCatalog.DataFile, VariableNameCatalog.MetaFile);
        var stems = layout.ScriptStems().ToArray();
        var missing = stems.Where(s => NeedsMetadata("scripts/" + s + ".json", "scripts/" + s + TranslationLayout.Sidecar))
            .Select(GamePath.LogicalSpelling).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var anchors = new Dictionary<string, TranslationMetadata>(StringComparer.OrdinalIgnoreCase);
        (LiteralCatalog? Literals, VariableNameCatalog? Variables) roots = default;
        string? scanError = null;
        if ((needLiterals || needVariables || missing.Count != 0) && source is not null)
        {
            try
            {
                roots = LocalizationWorkspace.ScanCatalogs(source, encoding, new(), Manifest, needLiterals, needVariables,
                    c => anchors.Add(c.Metadata.Script, c.Metadata), missing);
            }
            catch (Exception ex) when (CatalogError(ex)) { scanError = ex.Message; }
        }

        int recovered = 0;
        var skipped = new List<string>();
        if (layout.HasData(LiteralCatalog.DataFile) || layout.HasMeta(LiteralCatalog.MetaFile))
            Literals = Read(LiteralCatalog.DataFile, LiteralCatalog.MetaFile, LocalizationJson.Context.LiteralMetadata,
                roots.Literals?.Metadata, m => m.Entries.Count, (m, entries) => new LiteralCatalog(m, entries));
        if (layout.HasData(VariableNameCatalog.DataFile))
            Variables = Read(VariableNameCatalog.DataFile, VariableNameCatalog.MetaFile, LocalizationJson.Context.VariableNameMetadata,
                roots.Variables?.Metadata, m => m.Entries.Count, (m, entries) => new VariableNameCatalog(m, entries, LoadReport));
        var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string stem in stems)
        {
            var catalog = Read("scripts/" + stem + ".json", "scripts/" + stem + TranslationLayout.Sidecar, LocalizationJson.Context.TranslationMetadata,
                anchors.GetValueOrDefault(GamePath.LogicalSpelling(stem)), m => m.Entries.Count, (m, entries) =>
                {
                    ValidateCatalog(m, entries);
                    return new TranslationCatalog(entries, m);
                });
            if (catalog is null) continue;
            var key = ScriptLocalization.NormalizePath(catalog.Metadata.Script);
            if (duplicates.Contains(key) || !catalogs.TryAdd(key, catalog))
            {
                duplicates.Add(key); catalogs.Remove(key);
                LoadReport.Warn("duplicate-catalog", key, null, "Multiple catalogs identify this resource; all were skipped.");
            }
        }
        if (recovered != 0 || skipped.Count != 0)
            LoadReport.Warn(skipped.Count == 0 ? "catalog-rebuilt" : "catalog-load", "", null,
                $"Rebuilt {recovered} missing sidecar(s) in game export order; skipped {skipped.Count}." +
                (skipped.Count == 0 ? "" : " " + string.Join("; ", skipped)));

        T? Read<T, TMeta>(string dataFile, string metaFile, JsonTypeInfo<TMeta> type, TMeta? rebuilt,
            Func<TMeta, int> count, Func<TMeta, List<VnttEntry>, T> bind) where T : class where TMeta : class
        {
            bool recovering = false;
            try
            {
                string meta = layout.Meta(metaFile);
                recovering = !Path.Exists(meta);
                var entries = LocalizationJson.Read(layout.Data(dataFile), LocalizationJson.Context.ListVnttEntry);
                if (!recovering) return bind(LocalizationJson.Read(meta, type), entries);
                if (rebuilt is null) throw new InvalidDataException(scanError ?? (source is null
                    ? "Missing metadata; supply the original game to reconstruct it." : "Resource not found in the current game export."));
                int expected = count(rebuilt);
                if (expected != entries.Count)
                {
                    LoadReport.Rejected += Math.Max(expected, entries.Count);
                    throw new InvalidDataException($"The current game exports {expected} entries, translation has {entries.Count}; cannot align by order.");
                }
                var catalog = bind(rebuilt, entries);
                recovered++;
                return catalog;
            }
            catch (Exception ex) when (CatalogError(ex))
            {
                if (recovering) skipped.Add($"{dataFile}: {ex.Message.ReplaceLineEndings(" ")}");
                else LoadReport.Warn("catalog-load", dataFile, null, ex.Message);
                return null;
            }
        }
    }

    private static bool CatalogError(Exception ex) => ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException or NotSupportedException;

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
            // Packages with no name fields have nothing to validate here. Leave their text to the VM.
            if (!catalog.Entries.Any(e => e.Name is not null || e.Names is { Count: > 0 })) continue;
            using var input = source.TryOpenResource(path);
            if (input is null) { report.Warn("source-missing", path, null, "Cannot validate name translations."); continue; }
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            var script = LsbScript.Read(buffer.ToArray(), encoding, deferText: true);
            ScriptLocalization.Apply(script, path, catalog, names, report);
            foreach (var a in catalog.Metadata.Entries.Where(a => a.OriginalNames.Count > 0))
                if ((uint)a.CommandIndex < script.Commands.Count) _ = script.Commands[a.CommandIndex].Text;
        }
        return [0xef, 0xbb, 0xbf, .. LsbExtendedFormat.Utf8.GetBytes(table.Translate(names.Resolve(report)))];
    }

    public static void WriteCatalog(string languageDirectory, TranslationCatalog catalog)
    {
        var layout = TranslationLayout.Read(languageDirectory);
        // Editing an existing flat catalog must not hide its siblings by creating translate/.
        WriteCatalog(layout.Split || layout.HasMessages() ? layout : new(languageDirectory), catalog);
    }

    internal static void WriteCatalog(TranslationLayout layout, TranslationCatalog catalog)
    {
        var stem = "scripts/" + ScriptLocalization.NormalizePath(catalog.Metadata.Script);
        LocalizationJson.Write(layout.Data(stem + ".json"), catalog.Entries, LocalizationJson.Context.ListVnttEntry);
        LocalizationJson.Write(layout.Meta(stem + TranslationLayout.Sidecar), catalog.Metadata, LocalizationJson.Context.TranslationMetadata);
    }

    private static void ValidateCatalog(TranslationMetadata meta, List<VnttEntry> entries)
    {
        if (meta.FormatVersion != 1 || string.IsNullOrEmpty(meta.Script) || meta.Entries is null
            || meta.Entries.Any(a => a is null || a.Script is null || a.Kind is null || a.Slot is null || a.OriginalHash is null
                || a.NameKeys is null || a.OriginalNames is null || a.NameKeys.Any(n => n is null) || a.OriginalNames.Any(n => n is null))
            || entries.Any(e => e is null || e.Message is null || e.Names?.Any(n => n is null) == true))
            throw new InvalidDataException("Incomplete catalog metadata or entries.");
        _ = ScriptLocalization.NormalizePath(meta.Script);
    }
}
