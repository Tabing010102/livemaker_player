using System.Text;
using System.Text.Json;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;

namespace LiveMaker.Cli.Commands;

internal sealed class LocalizationCommandOptions
{
    public required string Source { get; init; }
    public required string LanguageDirectory { get; init; }
    public string? OutputDirectory { get; init; }
    public required Encoding Encoding { get; init; }
    public required TranslationManifest Manifest { get; init; }
    public bool Overwrite { get; init; }
    public bool Json { get; init; }
    public bool IncludeLiterals { get; init; }
    public bool IncludeVariables { get; init; }

    public static LocalizationCommandOptions Parse(string[] arguments, bool import)
    {
        var paths = new List<string>();
        var fonts = new List<string>();
        var encoding = "cp932";
        string? language = null, displayName = null, output = null;
        var nameTable = NameTable.DefaultPath;
        var overwrite = false;
        var json = false;
        var literals = true;
        var variables = true;
        for (var i = 0; i < arguments.Length; i++)
        {
            string Value() => ++i < arguments.Length ? arguments[i] : throw new ArgumentException("Missing option value.");
            switch (arguments[i])
            {
                case "--encoding": encoding = Value(); break;
                case "--lang" when !import: language = Value(); break;
                case "--display-name" when !import: displayName = Value(); break;
                case "--font" when !import: fonts.Add(Value()); break;
                case "--name-table" when !import: nameTable = Value(); break;
                case "--output" when import: output = Value(); break;
                case "--no-literals" when !import: literals = false; break;
                case "--no-variables" when !import: variables = false; break;
                case "--overwrite": overwrite = true; break;
                case "--json": json = true; break;
                default:
                    if (arguments[i].StartsWith('-')) throw new ArgumentException($"Unknown option: {arguments[i]}");
                    paths.Add(arguments[i]); break;
            }
        }
        if (paths.Count != 2) throw new ArgumentException("Expected source and language-directory paths.");
        language ??= Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths[1])));
        if (string.IsNullOrWhiteSpace(language)) throw new ArgumentException("Specify a nonempty --lang.");
        ValidateDestination(paths[0], output ?? paths[1]);
        return new()
        {
            Source = paths[0], LanguageDirectory = paths[1], OutputDirectory = output, Encoding = new LmEncoding(encoding).GameEncoding,
            Manifest = new() { Language = language, DisplayName = displayName ?? language, Fonts = fonts, NameTablePath = nameTable },
            Overwrite = overwrite, Json = json, IncludeLiterals = literals, IncludeVariables = variables
        };
    }

    internal static void ValidateDestination(string source, string destination)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Directory.Exists(source) ? source : Path.GetDirectoryName(Path.GetFullPath(source))!));
        var output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(root, output, comparison)) throw new ArgumentException("Destination must be a language directory, not the game root.");
        if (output.StartsWith(root + Path.DirectorySeparatorChar, comparison))
        {
            var relative = Path.GetRelativePath(root, output).Replace('\\', '/').Split('/');
            if (relative.Length != 2 || !relative[0].Equals("translations", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Inside a game directory, use translations/<lang> as destination.");
        }
    }

    public static void WriteReport(CommandContext context, LocalizationReport report, bool json, bool import)
    {
        if (json) context.Output.WriteLine(JsonSerializer.Serialize(report, LocalizationJson.Context.LocalizationReport));
        else
        {
            if (import) context.Output.WriteLine($"Scripts: {report.Scripts}; accepted: {report.Accepted}; changed: {report.Changed}; rejected: {report.Rejected}");
            else
            {
                context.Output.WriteLine($"Scripts: {report.Scripts}; TextIns pages: {report.TextPages}; named pages: {report.NamedPages}; multi-name pages: {report.MultipleNamePages}");
                context.Output.WriteLine($"Name keys: {report.NameKeys.Count}; table matches: {report.FoundNameKeys.Count}; style-marked pages: {report.PagesWithStyleMarkers}; multi-decorator pages: {report.PagesWithMultipleDecorators}; ruby pages: {report.PagesWithRuby}");
                context.Output.WriteLine($"Cinema text segments: {report.CinemaSegments}; whole-file text resources: {report.Resources.Count}");
                foreach (var pair in report.PropertyKinds.OrderBy(p => p.Key, StringComparer.Ordinal)) context.Output.WriteLine($"PR_TEXT {pair.Key}: {pair.Value}");
            }
            var recovery = report.Diagnostics.FirstOrDefault(d => d is { Script: "", Code: "catalog-rebuilt" or "catalog-load" });
            if (recovery is not null) context.Output.WriteLine(recovery.Message);
            foreach (var group in report.Diagnostics.Where(d => d != recovery).GroupBy(d => d.Code).OrderBy(g => g.Key, StringComparer.Ordinal))
                context.Output.WriteLine($"Report {group.Key}: {group.Count()}");
            if (report.LiteralRoles.Count > 0) context.Output.WriteLine($"Literal occurrences: {report.LiteralRoles.Values.Sum()}");
            if (report.LiteralHits.Count > 0) context.Output.WriteLine($"Literals: {report.LiteralHits.Count}; hits: {report.LiteralHits.Values.Sum()}; protected: {report.LiteralRejections.Count}");
        }
    }

    public static int Fail(CommandContext context, Exception exception, string usage)
    {
        context.Error.WriteLine(exception.Message);
        if (exception is ArgumentException && exception is not EncoderFallbackException and not DecoderFallbackException)
        { context.Error.WriteLine($"Usage: {usage}"); return 2; }
        return 1;
    }
}
