using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Cli.Commands;

public sealed class ExportVnttCommand : ICliCommand
{
    public string Name => "export-vntt";
    public string Description => "Export VNTT pages, names, properties, cinema text and anchor metadata into a language directory.";
    public string Usage => "lmplayer export-vntt <game.exe|game-dir|extracted-dir> <translations/lang> [--lang code] [--display-name text] [--font name] [--name-table path] [--encoding name|codepage] [--overwrite] [--json]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            var options = LocalizationCommandOptions.Parse(arguments, import: false);
            using var source = GameSurveyFileSource.Open(options.Source, options.Encoding);
            var report = LocalizationWorkspace.Export(source, options.Encoding, options.LanguageDirectory, options.Manifest, options.Overwrite);
            LocalizationCommandOptions.WriteReport(context, report, options.Json, import: false);
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or NotSupportedException)
        { return LocalizationCommandOptions.Fail(context, ex, Usage); }
    }
}
