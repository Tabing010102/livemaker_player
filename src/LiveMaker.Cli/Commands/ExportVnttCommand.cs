using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Cli.Commands;

public sealed class ExportVnttCommand : ICliCommand
{
    public string Name => "export-vntt";
    public string Description => "Export VNTT arrays to translate/ and anchors/reports to meta/. Give only translate/ to the translator. / 只把 translate/ 交给翻译软件；译好后按原路径放回，保留 meta/ 和 manifest.json。--no-literals、--no-variables 分别跳过字面量和变量名。";
    public string Usage => "lmplayer export-vntt <game.exe|game-dir|extracted-dir> <translations/lang> [--lang code] [--display-name text] [--font name] [--name-table path] [--encoding name|codepage] [--no-literals] [--no-variables] [--overwrite] [--json]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            var options = LocalizationCommandOptions.Parse(arguments, import: false);
            using var source = GameSurveyFileSource.Open(options.Source, options.Encoding);
            var report = LocalizationWorkspace.Export(source, options.Encoding, options.LanguageDirectory, options.Manifest, options.Overwrite, options.IncludeLiterals, options.IncludeVariables);
            LocalizationCommandOptions.WriteReport(context, report, options.Json, import: false);
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or NotSupportedException)
        { return LocalizationCommandOptions.Fail(context, ex, Usage); }
    }
}
