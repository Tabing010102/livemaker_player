using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Cli.Commands;

public sealed class ExportVnttCommand : ICliCommand
{
    public string Name => "export-vntt";
    public string Description => "Export pages, names, properties, cinema text, literals and variable names: VNTT arrays to translate/, anchors and the report to meta/. --no-literals and --no-variables skip those catalogs. / 导出正文、人名、属性、动画文字、字面量和变量名：待翻译的 VNTT 数组写入 translate/，锚点和报告写入 meta/。--no-literals、--no-variables 分别跳过字面量和变量名。";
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
