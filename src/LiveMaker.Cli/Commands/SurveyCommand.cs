using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Core.Formats.Lsb.Survey;

namespace LiveMaker.Cli.Commands;

public sealed class SurveyCommand : ICliCommand
{
    public string Name => "survey";
    public string Description => "Survey a game archive or extracted resources, including scripts, rich text and name tables.";
    public string Usage => "lmplayer survey <game.exe|game-directory|extracted-directory> [--encoding <name|codepage>] [--official-dir <directory>] [--json]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            var options = LsbCliOptions.Parse(arguments, dump: false);
            using var source = GameSurveyFileSource.Open(options.Path, options.Encoding);
            var report = GameSurvey.Run(source, options.Encoding,
                options.OfficialDirectory is { } official ? new DirectorySurveyFileSource(official) : null);
            if (options.Json)
            {
                var json = new SurveyJsonContext(new JsonSerializerOptions
                {
                    WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                context.Output.WriteLine(JsonSerializer.Serialize(report, json.SurveyReport));
            }
            else WriteText(context.Output, report);
            return 0;
        }
        catch (ArgumentException ex) { context.Error.WriteLine($"{ex.Message}\nUsage: {Usage}"); return 2; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or NotSupportedException)
        { context.Error.WriteLine(ex.Message); return 1; }
    }

    private static void WriteText(TextWriter output, SurveyReport r)
    {
        output.WriteLine($"Files: {r.Files}; uncompressed bytes: {r.UncompressedBytes}");
        output.WriteLine(r.Archive is { } a ? $"Archive: VF v{a.Version}; source={a.SourceKind}; entries: {a.Entries}; TScramble entries: {a.ScrambledEntries}; stored bytes: {a.StoredBytes}; payload bytes: {a.PayloadBytes}; offset: {a.ArchiveOffset}; directory bytes: {a.DirectoryBytes}"
            : "Archive metadata: unavailable (directory source)");
        if (r.Archive is { } archive) Table("Archive encryption flags", archive.EncryptionFlags);
        Table("File types", r.FileTypes); Table("Storage methods", r.StorageMethods); Table("Media signatures", r.MediaSignatures);
        Table("Audio by directory and type", r.AudioTypesByDirectory);
        output.WriteLine($"Scripts: {r.Scripts}; bytes: {r.ScriptBytes}; commands: {r.Commands}; command kinds: {r.CommandCounts.Count}; compiled functions: {r.CompiledFunctions.Count}");
        Table("LSB versions", r.ScriptVersions); Table("Commands", r.CommandCounts); Table("Compiled functions", r.CompiledFunctions);
        Table("Source functions", r.SourceFunctions); Table("Source functions in variable glyphs", r.SourceFunctionsInVariables);
        Table("Source functions in literal Calc arguments", r.SourceFunctionsInCalc);
        output.WriteLine($"Dynamic Calc arguments: {r.DynamicCalcCalls}; expression lexing errors: {r.ExpressionErrors.Count}");
        foreach (var error in r.ExpressionErrors) output.WriteLine($"  {error}");
        output.WriteLine($"TextIns: {r.TextIns}; with characters: {r.TextInsWithCharacters}; scripts with text: {r.ScriptsWithText}; without events/variables/images: {r.TextInsWithoutEventsVariablesImages}");
        Table("TpWord versions", r.TpWordVersions); Table("Glyphs", r.GlyphCounts); Table("Breaks", r.BreakCounts);
        output.WriteLine($"Variable glyphs (including HistChar): {r.VariableGlyphs}");
        Distribution("Page breaks per TextIns with characters", r.PageBreaksPerTextIns);
        output.WriteLine($"Page segments: {r.AllPageSegments}; with characters: {r.TextPageSegments}; without placeholders: {r.PagesWithoutPlaceholders}; with names: {r.PagesWithNames}; with multiple names: {r.PagesWithMultipleNames}");
        output.WriteLine($"Pages with multiple decorators: {r.PagesWithMultipleDecorators}; with ruby: {r.PagesWithRuby}; ruby decorators: {r.RubyDecorators}");
        Distribution("Characters per text page", r.CharactersPerPage);
        output.WriteLine($"Name keys: {r.NameKeys.Count}; found: {r.FoundNameKeys}; missing: {r.MissingNameKeys.Count}; table: {r.NameTablePath ?? "(absent)"}; rows: {r.NameTableRows}; rows ending in literal \\n: {r.NameTableRowsWithLiteralNewline}; name images: {r.NameImages}");
        Table("Name cross-checks", r.NameCrossChecks); Table("Name keys", r.NameKeys);
        output.WriteLine($"All HistChar keys: {r.HistoryNameKeys.Count}; keys with backslash: {r.HistoryNameKeysWithBackslash}; references with backslash: {r.HistoryNameReferencesWithBackslash}");
        foreach (var missing in r.MissingNameKeys) output.WriteLine($"  Missing name: {missing}");
        foreach (var missing in r.NameTableImagesMissing) output.WriteLine($"  Missing name image: {missing}");
        Table("Events with prefix", r.PrefixedEvents); Table("Events without prefix", r.UnprefixedEvents);
        Table("Glyphs after empty END boundaries", r.EmptyBatchBoundaryTails);
        foreach (var (path, names) in r.CompiledEventHandlers) output.WriteLine($"Compiled handler {path}: {names.Count} events: {string.Join(", ", names)}");
        foreach (var (path, names) in r.OfficialEventHandlers) output.WriteLine($"Official handler {path}: {names.Count} events: {string.Join(", ", names)}");
        Table("CREATECG/CHANGECG source types", r.GraphicsSources); Table("Page prefixes", r.PagePrefixes);
        Table("Prefixes before first character (appendix A)", r.FirstCharacterPrefixes);
        Table("Non-character glyphs in body range", r.BodyNonCharacters);
        Table("Non-character glyphs between first and last character (appendix A)", r.BetweenCharactersNonCharacters);
        Table("PR_TEXT value kinds", r.TextPropertyKinds);
        output.WriteLine("Text resources:");
        foreach (var file in r.TextResourceFiles) output.WriteLine($"  {file}");

        void Table(string title, Dictionary<string, long> counts)
        {
            output.WriteLine($"{title} ({counts.Count} kinds):");
            foreach (var (key, count) in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
                output.WriteLine($"  {(key.Length == 0 ? "(empty)" : key)}: {count}");
        }
        void Distribution(string title, DistributionSummary stats) => output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{title}: mean={stats.Mean:F3}; P90={stats.P90}; maximum={stats.Maximum}; count={stats.Count}"));
    }
}

[JsonSerializable(typeof(SurveyReport))]
internal partial class SurveyJsonContext : JsonSerializerContext;
