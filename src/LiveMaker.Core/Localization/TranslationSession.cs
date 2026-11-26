using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Localization;

/// <summary>Render-thread owned language selection. Every reload starts with the original files.</summary>
public sealed class TranslationSession(GameFileSystem files, VfsScriptSource scripts, LmEncoding encoding)
{
    public TranslationPackage? Package { get; private set; }
    public string? Language => files.Language;
    public TranslationSources Sources => files.TranslationSources;
    public LocalizationReport Report { get; private set; } = new();
    public IReadOnlyList<AvailableLanguage> Discover()
    {
        Sources.DiscoverBuiltIn((path, e) => Report.Warn("manifest-load", Path.GetFileName(path), null, e.Message));
        return Sources.Languages;
    }

    public void RemoveSource(string source, LmVm? vm = null)
    {
        if (!Sources.External.Contains(source, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("Not an external source.", nameof(source));
        if (string.Equals(Sources.Find(Language)?.Source, source, StringComparison.OrdinalIgnoreCase)) Select(null, vm);
        Sources.Remove(source);
    }

    public void Select(string? language, LmVm? vm = null)
    {
        // Parse before swapping the mount so a half-written manifest leaves the active language intact.
        if (language != null && Sources.Find(language) == null) Discover();
        using var source = language is null ? null : GameSurveyFileSource.Open(files.Archive?.Path ?? files.GameDirectory, encoding.GameEncoding);
        var package = language is null ? null : TranslationPackage.Load(files.LanguageDirectory(language), source, encoding.GameEncoding);
        if (package is not null) Sources.RefreshDisplayName(language!, package.Manifest.DisplayName);
        var previousNamePath = Package?.Manifest.NameTablePath ?? NameTable.DefaultPath;
        files.SetLanguage(language); Package = package;
        var previousScripts = ClearScripts(); scripts.Transform = null;
        Report = package is null ? new() : RuntimeTranslation.Install(package, files, scripts, encoding, source);
        if (package is not null) { Report.Rejected += package.LoadReport.Rejected; Report.Diagnostics.AddRange(package.LoadReport.Diagnostics); }
        if (vm is null) return;
        var names = RefreshNames(vm, package?.Manifest.NameTablePath ?? previousNamePath);
        vm.RefreshLocalization(previousScripts, names);
    }

    public void Reload(LmVm? vm = null) => Select(Language, vm);

    // --load-slot restores a snapshot after selection. Rebind its frames and names to the already
    // installed package; this is not an F9/hot reload and must not reconstruct its metadata again.
    public void RefreshAfterLoad(LmVm vm) => vm.RefreshLocalization(ClearScripts(), RefreshNames(vm, Package?.Manifest.NameTablePath ?? NameTable.DefaultPath));

    private Dictionary<string, LsbScript> ClearScripts()
    {
        var previous = scripts.CachedScripts.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        scripts.ClearCache();
        return previous;
    }

    private Dictionary<string, string> RefreshNames(LmVm vm, string path)
    {
        var changed = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!files.Exists(path)) return changed;
        using var stream = files.OpenRead(path);
        var replacement = NameTable.Parse(encoding.ReadText(stream), path);
        // Match image keys rather than assuming a particular game's DB table name.
        foreach (var table in vm.Expressions.Database.Tables)
        {
            int image = table.FieldIndex("画像"), text = table.FieldIndex("文字列");
            if (image < 0 || text < 0) continue;
            foreach (var row in table.Records)
                if (replacement.Resolve(row[image].AsString()) is { } name)
                {
                    var old = row[text].AsString();
                    var value = name + (old.EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n" : "");
                    changed[old] = value; row[text] = value;
                }
        }
        return changed;
    }
}
