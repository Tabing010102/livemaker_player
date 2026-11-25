using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Localization;

/// <summary>Installs runtime script and name-table translations without touching game files.</summary>
public static class RuntimeTranslation
{
    public static LocalizationReport Install(TranslationPackage package, GameFileSystem files, VfsScriptSource scripts, LmEncoding encoding, ISurveyFileSource? source = null)
    {
        var report = new LocalizationReport();
        var resources = package.Literals is null ? null : LiteralResources.FromGame(files, encoding.GameEncoding, report);
        package.Literals?.InitializeReport(report);
        scripts.Transform = (path, script) =>
        {
            if (files.Resolve(path)?.Layer != GameFileLayer.Translation) package.Apply(script, path, report: report, resources: resources);
            return script;
        };
        if (files.Resolve(package.Manifest.NameTablePath)?.Layer != GameFileLayer.Translation)
        {
            using var owned = source is null ? GameSurveyFileSource.Open(files.Archive?.Path ?? files.GameDirectory, encoding.GameEncoding) : null;
            var bytes = package.CreateNameTableOverride(source ?? owned!, encoding.GameEncoding, report);
            if (bytes is not null) files.SetTranslationOverride(package.Manifest.NameTablePath, bytes);
        }
        return report;
    }
}
