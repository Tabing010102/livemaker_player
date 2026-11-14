using System.Globalization;
using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Formats.Lsb.Survey;

public static class GameSurvey
{
    /// <summary>Uses the same survey rules for already loaded binary or XML scripts, without scanning media.</summary>
    public static SurveyReport AnalyzeScripts(IEnumerable<(string Path, LsbScript Script)> scripts)
    {
        var report = new SurveyReport(); var breaks = new List<int>(); var characters = new List<int>();
        foreach (var (path, script) in scripts) AnalyzeScript(report, script, path, breaks, characters);
        report.PageBreaksPerTextIns = DistributionSummary.From(breaks);
        report.CharactersPerPage = DistributionSummary.From(characters);
        return report;
    }
    public static SurveyReport Run(ISurveyFileSource source, Encoding encoding, ISurveyFileSource? officialSource = null)
    {
        var report = new SurveyReport { Files = source.Files.Count, Archive = source.ArchiveInfo };
        var pageBreaks = new List<int>();
        var pageCharacters = new List<int>();
        foreach (var file in source.Files)
        {
            var extension = Path.GetExtension(file.Name).ToLowerInvariant();
            Increment(report.FileTypes, extension);
            if (extension is ".mid" or ".ogg" or ".wav" or ".mp3" or ".wma")
            {
                var name = file.Name.Replace('\\', '/');
                var slash = name.LastIndexOf('/');
                Increment(report.AudioTypesByDirectory, $"{(slash < 0 ? "(root)" : name[..slash])}:{extension}");
            }
            if (file.StorageMethod is { } method) Increment(report.StorageMethods, method);
            if (file.UncompressedSize is { } size) report.UncompressedBytes += size;
            if (extension is ".txt" or ".tsv" or ".lpm") report.TextResourceFiles.Add(file.Name);
            if (extension == ".lsb")
            {
                using var input = source.OpenRead(file.Name);
                using var buffer = new MemoryStream();
                input.CopyTo(buffer);
                var bytes = buffer.ToArray();
                report.ScriptBytes += bytes.Length;
                if (file.UncompressedSize is null) report.UncompressedBytes += bytes.Length;
                var script = LsbScript.Read(bytes, encoding);
                AnalyzeScript(report, script, file.Name, pageBreaks, pageCharacters);
            }
            else if (extension is ".gal" or ".lcm" or ".lmt")
            {
                using var input = source.OpenRead(file.Name);
                var buffer = new byte[16];
                var length = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                var signatureLength = extension == ".gal" ? Math.Min(buffer.AsSpan(0, length).StartsWith("GaleX"u8) ? 8 : 7, length) : Math.Min(13, length);
                Increment(report.MediaSignatures, Encoding.ASCII.GetString(buffer, 0, signatureLength));
                if (file.UncompressedSize is null) report.UncompressedBytes += length + CountRemaining(input);
            }
            else if (file.UncompressedSize is null)
            {
                using var input = source.OpenRead(file.Name);
                report.UncompressedBytes += CountRemaining(input);
            }
        }
        report.PageBreaksPerTextIns = DistributionSummary.From(pageBreaks);
        report.CharactersPerPage = DistributionSummary.From(pageCharacters);
        ResolveNames(report, source, encoding);
        if (officialSource is not null)
            foreach (var pair in EventHandlerSurvey.ReadOfficial(officialSource)) report.OfficialEventHandlers.Add(pair.Key, pair.Value);
        return report;
    }

    private static void AnalyzeScript(SurveyReport report, LsbScript script, string path, List<int> pageBreaks, List<int> pageCharacters)
    {
        report.Scripts++;
        Increment(report.ScriptVersions, script.Version.ToString(CultureInfo.InvariantCulture));
        report.Commands += script.Commands.Count;
        var handlers = EventHandlerSurvey.ReadCompiled(script);
        if (handlers.Count != 0) report.CompiledEventHandlers.Add(path, handlers);
        var hasText = false;
        foreach (var command in script.Commands)
        {
            Increment(report.CommandCounts, command.Type.ToString());
            foreach (var expression in command.Expressions())
            {
                var literals = new LiteralAssignments();
                foreach (var operation in expression.Operations)
                {
                    if (operation.Operator != OperatorType.Function || operation.Function is not { } function)
                    {
                        literals.Observe(operation);
                        continue;
                    }
                    Increment(report.CompiledFunctions, function.ToString());
                    if (function == CalcFunction.Calc)
                    {
                        if (operation.Operands.Count != 0 && literals.Resolve(operation.Operands[0]) is Operand.String literal)
                            AnalyzeExpression(report, literal.Value.Text, report.SourceFunctionsInCalc, $"{path}:{command.Index}:Calc");
                        else report.DynamicCalcCalls++;
                    }
                    if (function == CalcFunction.SetProp && operation.Operands.Count == 3
                        && literals.Resolve(operation.Operands[1]) is Operand.Integer { Value: (int)PropertyType.PR_TEXT })
                        Increment(report.TextPropertyKinds, literals.Resolve(operation.Operands[2]) is Operand.String ? "function constant" : "function expression");
                    literals.Observe(operation);
                }
            }
            foreach (var component in command.Components.Where(c => c.Property == PropertyType.PR_TEXT))
                Increment(report.TextPropertyKinds, IsStringConstant(component.Expression) ? "component constant" : "component expression");
            if (command.Type == CommandType.SetProp && IsIntegerConstant(command.Get<LiveParser>("ObjProp"), (int)PropertyType.PR_TEXT))
                Increment(report.TextPropertyKinds, IsStringConstant(command.Get<LiveParser>("Value")) ? "SetProp constant" : "SetProp expression");
            if (command.Text is not { } text) continue;
            report.TextIns++;
            Increment(report.TpWordVersions, text.Version.ToString(CultureInfo.InvariantCulture));
            if (text.CharacterCount != 0)
            {
                hasText = true;
                report.TextInsWithCharacters++;
                pageBreaks.Add(text.Glyphs.Count(g => g is ReturnGlyph { Kind: TextBreak.Page }));
                if (!text.Glyphs.Any(g => g is EventGlyph or VariableGlyph or ImageGlyph)) report.TextInsWithoutEventsVariablesImages++;
            }
            report.RubyDecorators += text.Decorators.Count(d => d.Ruby.Text.Length != 0);
            for (var i = 0; i < text.Glyphs.Count; i++)
            {
                var glyph = text.Glyphs[i];
                Increment(report.GlyphCounts, glyph.Type.ToString());
                if (glyph is ReturnGlyph r) Increment(report.BreakCounts, r.Kind.ToString());
                if (glyph is VariableGlyph { Expression: { } source })
                {
                    AnalyzeExpression(report, source.Text, report.SourceFunctionsInVariables, $"{path}:{command.Index}:glyph {i}");
                    if (glyph is VariableGlyph { IsHistory: true })
                    {
                        try
                        {
                            foreach (var key in TextPageSegmenter.FindHistoryNameKeys(source.Text)) Increment(report.HistoryNameKeys, key);
                        }
                        catch (ExpressionLexException) { /* Already recorded by AnalyzeExpression. */ }
                    }
                }
                if (glyph is EventGlyph e)
                {
                    Increment(e.EndBatch ? report.PrefixedEvents : report.UnprefixedEvents, e.Name);
                    if (e.IsBatchBoundaryOnly)
                        Increment(report.EmptyBatchBoundaryTails, string.Join(", ", text.Glyphs.Skip(i + 1).Select(PrefixKind)));
                    if (e.Name is "CREATECG" or "CHANGECG")
                    {
                        var value = e.Arguments.Count > 1 ? e.Arguments[1] : "";
                        var kind = value.StartsWith('$') ? "color" : Path.GetExtension(value).ToLowerInvariant();
                        Increment(report.GraphicsSources, $"{e.Name}:{kind}");
                    }
                }
            }
            foreach (var page in TextPageSegmenter.Split(text))
            {
                report.AllPageSegments++;
                if (!page.ShouldExport) continue;
                report.TextPageSegments++;
                pageCharacters.Add(page.CharacterCount);
                if (!page.NeedsPlaceholders) report.PagesWithoutPlaceholders++;
                if (page.Names.Count != 0) report.PagesWithNames++;
                if (page.Names.Count > 1) report.PagesWithMultipleNames++;
                foreach (var name in page.Names)
                {
                    Increment(report.NameKeys, name.Key);
                    Increment(report.NameCrossChecks, name.CrossCheck.ToString());
                }
                var prefix = string.Join(", ", text.Glyphs.Skip(page.Prefix.Start).Take(page.Prefix.Length).Select(PrefixKind));
                Increment(report.PagePrefixes, prefix.Length == 0 ? "(none)" : prefix);
                var characters = text.Glyphs.Skip(page.Body.Start).Take(page.Body.Length).OfType<CharacterGlyph>().ToArray();
                var decorators = characters.Select(c => c.Decorator).Distinct().ToArray();
                if (decorators.Length > 1) report.PagesWithMultipleDecorators++;
                if (decorators.Any(d => d >= 0 && d < text.Decorators.Count && text.Decorators[d].Ruby.Text.Length != 0)) report.PagesWithRuby++;
                var firstChar = -1;
                var lastChar = -1;
                for (var i = page.Body.Start; i < page.Body.End; i++)
                {
                    if (text.Glyphs[i] is CharacterGlyph)
                    {
                        if (firstChar == -1) firstChar = i;
                        lastChar = i;
                    }
                    else Increment(report.BodyNonCharacters, GlyphKind(text.Glyphs[i]));
                }
                for (var i = firstChar + 1; i < lastChar; i++)
                    if (text.Glyphs[i] is not CharacterGlyph) Increment(report.BetweenCharactersNonCharacters, GlyphKind(text.Glyphs[i]));
                var charPrefix = string.Join(", ", text.Glyphs.Skip(page.Range.Start).Take(firstChar - page.Range.Start).Select(PrefixKind));
                Increment(report.FirstCharacterPrefixes, charPrefix.Length == 0 ? "(none)" : charPrefix);
            }
        }
        if (hasText) report.ScriptsWithText++;
    }

    private static bool IsStringConstant(LiveParser expression) => LiteralAssignments.Result(expression) is Operand.String;
    private static bool IsIntegerConstant(LiveParser expression, int value) => LiteralAssignments.Result(expression) is Operand.Integer integer && integer.Value == value;

    private static string GlyphKind(Glyph glyph) => glyph switch
    {
        EventGlyph e => e.Name,
        ReturnGlyph r => r.Kind.ToString(),
        _ => glyph.Type.ToString()
    };

    private static string PrefixKind(Glyph glyph) => glyph is EventGlyph e
        ? e.EndBatch ? $"{e.Name}(END)" : e.Name : GlyphKind(glyph);

    private static void AnalyzeExpression(SurveyReport report, string source, Dictionary<string, long> counts, string location)
    {
        try
        {
            foreach (var function in ExpressionLexer.FindFunctionCalls(source))
            {
                Increment(counts, function.Value);
                Increment(report.SourceFunctions, function.Value);
            }
        }
        catch (ExpressionLexException ex) { report.ExpressionErrors.Add($"{location}: {ex.Message}"); }
    }

    private static void ResolveNames(SurveyReport report, ISurveyFileSource source, Encoding encoding)
    {
        const string tableReference = "グラフィック\\名前\\名前.txt";
        var table = source.Files.FirstOrDefault(f => GamePath.Normalize(f.Name).Equals(tableReference, StringComparison.OrdinalIgnoreCase));
        var rows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var stream = source.TryOpenResource(tableReference);
        if (stream is not null)
        {
            report.NameTablePath = table?.Name ?? tableReference.Replace('\\', '/');
            using var reader = new StringReader(new LmEncoding(encoding).ReadText(stream, leaveOpen: true));
            var headers = reader.ReadLine()?.Split('\t') ?? [];
            var imageColumn = Array.IndexOf(headers, "画像");
            var textColumn = Array.IndexOf(headers, "文字列");
            if (imageColumn < 0 || textColumn < 0) throw new InvalidDataException("Name TSV must have 画像 and 文字列 columns.");
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0) continue;
                var cells = line.Split('\t');
                if (cells.Length <= Math.Max(imageColumn, textColumn)) throw new InvalidDataException("Incomplete name TSV row.");
                var key = cells[imageColumn].Replace('/', '\\');
                var value = cells[textColumn];
                report.NameTableRows++;
                if (value.EndsWith("\\n", StringComparison.Ordinal)) report.NameTableRowsWithLiteralNewline++;
                rows.Add(key, value);
            }
            var images = source.Files.Select(f => f.Name.Replace('\\', '/'))
                .Where(n => n.StartsWith("グラフィック/名前/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".gal", StringComparison.OrdinalIgnoreCase))
                .Select(n => n["グラフィック/名前/".Length..].Replace('/', '\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
            report.NameImages = images.Count;
            report.NameTableImagesMissing.AddRange(rows.Keys.Where(k => !images.Contains(k)).Order(StringComparer.Ordinal));
        }
        foreach (var key in report.NameKeys.Keys.Order(StringComparer.Ordinal))
        {
            if (rows.TryGetValue(key + ".gal", out var value))
            {
                report.FoundNameKeys++;
                report.ResolvedNames.Add(key, value.EndsWith("\\n", StringComparison.Ordinal) ? value[..^2] : value);
            }
            else report.MissingNameKeys.Add(key);
        }
    }

    private static void Increment(Dictionary<string, long> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static long CountRemaining(Stream stream)
    {
        if (stream.CanSeek) return stream.Length - stream.Position;
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            long count = 0;
            int read;
            while ((read = stream.Read(buffer)) != 0) count += read;
            return count;
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }
}
