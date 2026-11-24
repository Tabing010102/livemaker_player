using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Cli.Commands;

public sealed class ExportVnttCommand : ICliCommand
{
    public string Name => "export-vntt";
    public string Description => "Export pages, names, properties, cinema text and shared expression literals. --no-literals omits the literal catalog. / 导出正文、人名、属性、动画文字及全游戏字面量；--no-literals 关闭字面量导出。";
    public string Usage => "lmplayer export-vntt <game.exe|game-dir|extracted-dir> <translations/lang> [--lang code] [--display-name text] [--font name] [--name-table path] [--encoding name|codepage] [--no-literals] [--overwrite] [--json]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            var options = LocalizationCommandOptions.Parse(arguments, import: false);
            using var source = GameSurveyFileSource.Open(options.Source, options.Encoding);
            var report = LocalizationWorkspace.Export(source, options.Encoding, options.LanguageDirectory, options.Manifest, options.Overwrite, options.IncludeLiterals);
            LocalizationCommandOptions.WriteReport(context, report, options.Json, import: false);
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or NotSupportedException)
        { return LocalizationCommandOptions.Fail(context, ex, Usage); }
    }
}
