using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Formats.Lsc;

namespace LiveMaker.Core.Localization;

/// <summary>Directory orchestration shared by CLI and integrations. The source is always read-only.</summary>
public static class LocalizationWorkspace
{
    public static LocalizationReport Export(ISurveyFileSource source, Encoding encoding, string languageDirectory,
        TranslationManifest manifest, bool overwrite = false, bool includeLiterals = true, bool includeVariables = true)
    {
        if (manifest.FormatVersion != 1) throw new InvalidDataException("Unsupported manifest version.");
        if (!overwrite && Directory.Exists(languageDirectory) && Directory.EnumerateFileSystemEntries(languageDirectory).Any())
            throw new IOException("Export directory is not empty; use --overwrite to replace catalogs.");
        var report = new LocalizationReport();
        var (literals, variables) = ScanCatalogs(source, encoding, report, includeLiterals, includeVariables, languageDirectory, manifest);
        if (literals is not null) literals.Write(languageDirectory);
        else if (overwrite)
            foreach (var filename in new[] { LiteralCatalog.DataFile, LiteralCatalog.MetaFile })
                File.Delete(GamePath.GetContainedPath(languageDirectory, filename));
        if (variables is not null) variables.Write(languageDirectory);
        else if (overwrite)
            foreach (var filename in new[] { VariableNameCatalog.DataFile, VariableNameCatalog.MetaFile })
                File.Delete(GamePath.GetContainedPath(languageDirectory, filename));
        LocalizationJson.Write(GamePath.GetContainedPath(languageDirectory, "manifest.json"), manifest, LocalizationJson.Context.TranslationManifest);
        LocalizationJson.Write(GamePath.GetContainedPath(languageDirectory, "export-report.json"), report, LocalizationJson.Context.LocalizationReport);
        return report;
    }

    // Export and missing-sidecar recovery must enumerate precisely the same declarations and originals.
    // With no export directory this is a read-only scan of just the two requested catalogs.
    internal static (LiteralCatalog? Literals, VariableNameCatalog? Variables) ScanCatalogs(ISurveyFileSource source, Encoding encoding,
        LocalizationReport report, bool includeLiterals, bool includeVariables, string? languageDirectory = null, TranslationManifest? manifest = null)
    {
        var names = manifest is null ? null : NameTable.Load(source, encoding, manifest.NameTablePath);
        var variables = includeVariables ? new VariableNameScanner(source, encoding, report) : null;
        var paths = includeLiterals || includeVariables ? ResourcePaths(source).Select(ScriptLocalization.NormalizePath)
            .Where(p => !p.StartsWith("translations/", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        LprProject? editor = null;
        if (manifest is { WindowTitle: null } || variables is not null)
        {
            string? projectPath = Has("live.lpb") ? "live.lpb" : Has("live.lpr") ? "live.lpr" : null;
            if (projectPath is not null)
            {
                var bytes = ReadResource(source, projectPath);
                var project = projectPath == "live.lpb" ? LpbProject.Read(bytes, encoding) : (editor = LprProject.Read(bytes, new(encoding))).ToProject();
                if (manifest is not null) manifest.WindowTitle ??= project.ProjectName.Text;
                variables?.AddProject(project, projectPath);
            }
        }
        bool Has(string path) => paths.Contains(path) || source.Files.Any(f => f.Name.Equals(path, StringComparison.OrdinalIgnoreCase));
        var literals = includeLiterals ? new LiteralCatalog.Builder(new(paths)) : null;
        var scanned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in source.Files.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            var path = ScriptLocalization.NormalizePath(file.Name);
            if (path.StartsWith("translations/", StringComparison.OrdinalIgnoreCase)) continue;
            var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
            switch (extension)
            {
                case ".lsb":
                    var script = LsbScript.Read(ReadResource(source, file.Name), encoding);
                    if (languageDirectory is not null) TranslationPackage.WriteCatalog(languageDirectory, ScriptLocalization.Export(script, path, names, report));
                    literals?.Add(script, path);
                    variables?.AddScript(script, path);
                    scanned.Add(path);
                    break;
                case ".lcm" when languageDirectory is not null:
                    var cinema = LcmReader.Read(ReadResource(source, file.Name), encoding);
                    TranslationPackage.WriteCatalog(languageDirectory, CinemaLocalization.Export(cinema, path, report));
                    break;
                case ".lpm" when languageDirectory is not null:
                    var menu = LpmReader.Read(ReadResource(source, file.Name), encoding);
                    report.Resources.Add(new(path, menu.Xml is null ? "lpm-binary" : "lpm-xml",
                        menu.Buttons.SelectMany(b => b.Fields.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList()));
                    break;
                case ".txt" or ".tsv" when languageDirectory is not null: report.Resources.Add(new(path, extension[1..])); break;
            }
        }
        if (variables is not null)
        {
            // Archive surveys list VF entries; the VM can also load loose-only pages and editor source.
            foreach (var path in paths.Order(StringComparer.Ordinal))
            {
                if (path.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase) && !scanned.Contains(path))
                    variables.AddScript(LsbScript.Read(ReadResource(source, path), encoding), path);
                if (!path.EndsWith(".lsc", StringComparison.OrdinalIgnoreCase) || paths.Contains(Path.ChangeExtension(path, ".lsb"))) continue;
                if (editor is null && paths.Contains("live.lpr")) editor = LprProject.Read(ReadResource(source, "live.lpr"), new(encoding));
                variables.AddScript(LscReader.Read(ReadResource(source, path), new(encoding), editor), path);
            }
        }
        return (literals?.Build(report), variables?.Build());
    }

    public static LocalizationReport Import(ISurveyFileSource source, Encoding encoding, string languageDirectory,
        string? outputDirectory = null, bool overwrite = false)
    {
        var package = TranslationPackage.Load(languageDirectory, source, encoding);
        outputDirectory ??= languageDirectory;
        var separateOutput = !string.Equals(System.IO.Path.GetFullPath(languageDirectory), System.IO.Path.GetFullPath(outputDirectory), StringComparison.OrdinalIgnoreCase);
        if (separateOutput && !overwrite && Directory.Exists(outputDirectory) && Directory.EnumerateFileSystemEntries(outputDirectory).Any())
            throw new IOException("Output language directory is not empty; use --overwrite to replace it.");
        var report = new LocalizationReport { Rejected = package.LoadReport.Rejected };
        report.Diagnostics.AddRange(package.LoadReport.Diagnostics);
        var names = new NameTranslationMap();
        var table = NameTable.Load(source, encoding, package.Manifest.NameTablePath);
        var paths = package.Catalogs.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        LiteralResources? resources = null;
        var overlay = GamePath.GetContainedPath(languageDirectory, "files");
        if (package.Literals is { } literals)
        {
            literals.InitializeReport(report);
            var extra = Directory.Exists(overlay) ? Directory.EnumerateFiles(overlay, "*", new EnumerationOptions
            { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Select(p => Path.GetRelativePath(overlay, p)) : [];
            resources = new(ResourcePaths(source).Concat(extra), path =>
            {
                string physical = GamePath.GetContainedPath(overlay, path);
                return File.Exists(physical) ? File.OpenRead(physical) : source.TryOpenResource(path);
            }, encoding, report);
            paths.UnionWith(source.Files.Select(f => ScriptLocalization.NormalizePath(f.Name)).Where(p =>
                p.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase) && !p.StartsWith("translations/", StringComparison.OrdinalIgnoreCase)));
        }
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            using var stream = source.TryOpenResource(path);
            if (stream is null)
            {
                report.Rejected += package.Catalogs.GetValueOrDefault(path)?.Entries.Count ?? 0;
                report.Warn("source-missing", path, null, "Catalog source was not found.");
                continue;
            }
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            if (path.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase))
            {
                var script = LsbScript.Read(buffer.ToArray(), encoding);
                package.Apply(script, path, names, report, resources);
                WriteBytes(outputDirectory, "files/" + path, script.Write(LsbFileFormat.Utf8), overwrite);
                report.Scripts++;
            }
            else if (path.EndsWith(".lcm", StringComparison.OrdinalIgnoreCase))
            {
                var changed = report.Changed;
                package.Apply(LcmReader.Read(buffer.ToArray(), encoding), path, report);
                if (report.Changed != changed)
                    report.Warn("cinema-runtime", path, null, "Cinema text is applied by the runtime catalog loader; no Unicode binary LCM format is defined.");
            }
        }
        var resolved = names.Resolve(report);
        var physicalName = GamePath.GetContainedPath(overlay, package.Manifest.NameTablePath);
        var physicalBytes = File.Exists(physicalName) ? File.ReadAllBytes(physicalName) : null;
        package.Literals?.CheckTranslations(table, physicalBytes is null ? null : NameTable.Parse(new Text.LmEncoding(encoding).DecodeText(physicalBytes)), resolved, report);
        if (table is not null)
            WriteBytes(outputDirectory, "files/" + table.Path, separateOutput && physicalBytes is not null ? physicalBytes : Utf8Bom(table.Translate(resolved)), overwrite);
        // Keep catalogs with a separate output directory so runtime cinema replacement remains available.
        if (separateOutput)
        {
            foreach (var catalog in package.Catalogs.Values) TranslationPackage.WriteCatalog(outputDirectory, catalog);
            package.Literals?.Write(outputDirectory);
            package.Variables?.Write(outputDirectory);
            LocalizationJson.Write(GamePath.GetContainedPath(outputDirectory, "manifest.json"), package.Manifest, LocalizationJson.Context.TranslationManifest);
        }
        LocalizationJson.Write(GamePath.GetContainedPath(outputDirectory, "import-report.json"), report, LocalizationJson.Context.LocalizationReport);
        return report;
    }

    private static IEnumerable<string> ResourcePaths(ISurveyFileSource source) => source is GameSurveyFileSource game
        ? game.ResourcePaths() : source.Files.Select(f => f.Name);

    internal static byte[] ReadResource(ISurveyFileSource source, string path)
    {
        using var stream = source.TryOpenResource(path) ?? throw new FileNotFoundException("Resource not found.", path);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static byte[] Utf8Bom(string text) => [0xef, 0xbb, 0xbf, .. LsbExtendedFormat.Utf8.GetBytes(text)];

    private static void WriteBytes(string directory, string relativePath, byte[] bytes, bool overwrite)
    {
        var path = GamePath.GetContainedPath(directory, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        using var output = new FileStream(path, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write);
        output.Write(bytes);
    }
}
