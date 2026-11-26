using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Cli.Commands;

public sealed class ImportVnttCommand : ICliCommand
{
    public string Name => "import-vntt";
    public string Description => "Apply a split or legacy package, or a folder of just VNTT arrays. Missing anchors are rebuilt from the game and checked by file. / 可直接选翻译软件的输出文件夹；按文件核对重建的锚点，用 --output 将 Unicode 脚本和名字表写到另一包的 files/。";
    public string Usage => "lmplayer import-vntt <game.exe|game-dir|extracted-dir> <language-dir|message-folder> [--output translations/lang] [--encoding name|codepage] [--overwrite] [--json]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            var options = LocalizationCommandOptions.Parse(arguments, import: true);
            using var source = GameSurveyFileSource.Open(options.Source, options.Encoding);
            var report = LocalizationWorkspace.Import(source, options.Encoding, options.LanguageDirectory, options.OutputDirectory, options.Overwrite);
            LocalizationCommandOptions.WriteReport(context, report, options.Json, import: true);
            return report.Rejected == 0 && !report.Diagnostics.Any(d => d.Code is "name-conflict" or "catalog-load" or "duplicate-catalog" or "source-missing") ? 0 : 1;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
        { return LocalizationCommandOptions.Fail(context, ex, Usage); }
    }
}
