using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Localization;

/// <summary>Installs runtime script and name-table translations without touching game files.</summary>
public static class RuntimeTranslation
{
    public static LocalizationReport Install(TranslationPackage package, GameFileSystem files, VfsScriptSource scripts, LmEncoding encoding)
    {
        var report = new LocalizationReport();
        var resources = package.Literals is null ? null : new LiteralResources(files.EnumerateResourcePaths());
        package.Literals?.InitializeReport(report);
        scripts.Transform = (path, script) =>
        {
            if (files.Resolve(path)?.Layer != GameFileLayer.Translation) package.Apply(script, path, report: report, resources: resources);
            return script;
        };
        if (files.Resolve(package.Manifest.NameTablePath)?.Layer != GameFileLayer.Translation)
        {
            using var source = GameSurveyFileSource.Open(files.Archive?.Path ?? files.GameDirectory, encoding.GameEncoding);
            var bytes = package.CreateNameTableOverride(source, encoding.GameEncoding, report);
            if (bytes is not null) files.SetTranslationOverride(package.Manifest.NameTablePath, bytes);
        }
        return report;
    }
}
