using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Localization;

public sealed record AvailableLanguage(string Language, string DisplayName);

/// <summary>Render-thread owned language selection. Every reload starts with the original files.</summary>
public sealed class TranslationSession(GameFileSystem files, VfsScriptSource scripts, LmEncoding encoding)
{
    public TranslationPackage? Package { get; private set; }
    public string? Language => files.Language;
    public LocalizationReport Report { get; private set; } = new();
    public IReadOnlyList<AvailableLanguage> Discover()
    {
        var result = new List<AvailableLanguage>();
        if (!Directory.Exists(files.TranslationsDirectory)) return result;
        foreach (var directory in Directory.EnumerateDirectories(files.TranslationsDirectory).Order(StringComparer.Ordinal))
        {
            try
            {
                var manifest = LocalizationJson.Read(GamePath.GetContainedPath(directory, "manifest.json"), LocalizationJson.Context.TranslationManifest);
                if (manifest.FormatVersion == 1 && !string.IsNullOrWhiteSpace(manifest.DisplayName)) result.Add(new(Path.GetFileName(directory), manifest.DisplayName));
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or ArgumentException)
            { Report.Warn("manifest-load", Path.GetFileName(directory), null, ex.Message); }
        }
        return result;
    }

    public void Select(string? language, LmVm? vm = null)
    {
        // Parse before swapping the mount so a half-written manifest leaves the active language intact.
        var package = language is null ? null : TranslationPackage.Load(files.LanguageDirectory(language));
        var previousNamePath = Package?.Manifest.NameTablePath ?? NameTable.DefaultPath;
        var previousScripts = scripts.CachedScripts.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        files.SetLanguage(language); Package = package; scripts.ClearCache(); scripts.Transform = null;
        Report = package is null ? new() : RuntimeTranslation.Install(package, files, scripts, encoding);
        if (package is not null) Report.Diagnostics.AddRange(package.LoadReport.Diagnostics);
        if (vm is null) return;
        var names = RefreshNames(vm, package?.Manifest.NameTablePath ?? previousNamePath);
        vm.RefreshLocalization(previousScripts, names);
    }

    public void Reload(LmVm? vm = null) => Select(Language, vm);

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
