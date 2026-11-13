using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;

namespace LiveMaker.Core.Localization;

/// <summary>Directory orchestration shared by CLI and integrations. The source is always read-only.</summary>
public static class LocalizationWorkspace
{
    public static LocalizationReport Export(ISurveyFileSource source, Encoding encoding, string languageDirectory,
        TranslationManifest manifest, bool overwrite = false)
    {
        if (manifest.FormatVersion != 1) throw new InvalidDataException("Unsupported manifest version.");
        if (!overwrite && Directory.Exists(languageDirectory) && Directory.EnumerateFileSystemEntries(languageDirectory).Any())
            throw new IOException("Export directory is not empty; use --overwrite to replace catalogs.");
        var report = new LocalizationReport();
        var names = NameTable.Load(source, encoding, manifest.NameTablePath);
        foreach (var file in source.Files.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            var path = ScriptLocalization.NormalizePath(file.Name);
            if (path.StartsWith("translations/", StringComparison.OrdinalIgnoreCase)) continue;
            var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
            switch (extension)
            {
                case ".lsb":
                    var script = LsbScript.Read(ReadResource(source, file.Name), encoding);
                    TranslationPackage.WriteCatalog(languageDirectory, ScriptLocalization.Export(script, path, names, report));
                    break;
                case ".lcm":
                    var cinema = LcmReader.Read(ReadResource(source, file.Name), encoding);
                    TranslationPackage.WriteCatalog(languageDirectory, CinemaLocalization.Export(cinema, path, report));
                    break;
                case ".lpm":
                    var menu = LpmReader.Read(ReadResource(source, file.Name), encoding);
                    report.Resources.Add(new(path, menu.Xml is null ? "lpm-binary" : "lpm-xml",
                        menu.Buttons.SelectMany(b => b.Fields.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList()));
                    break;
                case ".txt":
                case ".tsv": report.Resources.Add(new(path, extension[1..])); break;
            }
        }
        LocalizationJson.Write(GamePath.GetContainedPath(languageDirectory, "manifest.json"), manifest, LocalizationJson.Context.TranslationManifest);
        LocalizationJson.Write(GamePath.GetContainedPath(languageDirectory, "export-report.json"), report, LocalizationJson.Context.LocalizationReport);
        return report;
    }

    public static LocalizationReport Import(ISurveyFileSource source, Encoding encoding, string languageDirectory,
        string? outputDirectory = null, bool overwrite = false)
    {
        var package = TranslationPackage.Load(languageDirectory);
        outputDirectory ??= languageDirectory;
        var separateOutput = !string.Equals(System.IO.Path.GetFullPath(languageDirectory), System.IO.Path.GetFullPath(outputDirectory), StringComparison.OrdinalIgnoreCase);
        if (separateOutput && !overwrite && Directory.Exists(outputDirectory) && Directory.EnumerateFileSystemEntries(outputDirectory).Any())
            throw new IOException("Output language directory is not empty; use --overwrite to replace it.");
        var report = new LocalizationReport();
        report.Diagnostics.AddRange(package.LoadReport.Diagnostics);
        var names = new NameTranslationMap();
        var table = NameTable.Load(source, encoding, package.Manifest.NameTablePath);
        foreach (var (path, catalog) in package.Catalogs.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            using var stream = source.TryOpenResource(path);
            if (stream is null)
            {
                report.Rejected += catalog.Entries.Count;
                report.Warn("source-missing", path, null, "Catalog source was not found.");
                continue;
            }
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            if (path.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase))
            {
                var script = LsbScript.Read(buffer.ToArray(), encoding);
                ScriptLocalization.Apply(script, path, catalog, names, report);
                WriteBytes(outputDirectory, "files/" + path, script.Write(LsbFileFormat.Utf8), overwrite);
                report.Scripts++;
            }
            else if (path.EndsWith(".lcm", StringComparison.OrdinalIgnoreCase))
            {
                var changed = report.Changed;
                CinemaLocalization.Apply(LcmReader.Read(buffer.ToArray(), encoding), path, catalog, report);
                if (report.Changed != changed)
                    report.Warn("cinema-runtime", path, null, "Cinema text is applied by the runtime catalog loader; no Unicode binary LCM format is defined.");
            }
        }
        var resolved = names.Resolve(report);
        if (table is not null)
            WriteBytes(outputDirectory, "files/" + table.Path, Utf8Bom(table.Translate(resolved)), overwrite);
        // Keep catalogs with a separate output directory so runtime cinema replacement remains available.
        if (separateOutput)
        {
            foreach (var catalog in package.Catalogs.Values) TranslationPackage.WriteCatalog(outputDirectory, catalog);
            LocalizationJson.Write(GamePath.GetContainedPath(outputDirectory, "manifest.json"), package.Manifest, LocalizationJson.Context.TranslationManifest);
        }
        LocalizationJson.Write(GamePath.GetContainedPath(outputDirectory, "import-report.json"), report, LocalizationJson.Context.LocalizationReport);
        return report;
    }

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
