using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Localization;

/// <summary>Half-open glyph ranges. The separator belongs to neither page and remains at SeparatorIndex.</summary>
public sealed record GlyphRange(int Start, int End)
{
    public int Length => End - Start;
}

public enum NameCrossCheck { Match, MissingHistoryExpression, Mismatch, InvalidHistoryExpression }
public sealed record PageName(string Key, int EventGlyphIndex, NameCrossCheck CrossCheck, IReadOnlyList<string> HistoryKeys);

public sealed class TextPageSegment
{
    public required int Index { get; init; }
    public required GlyphRange Range { get; init; }
    public required GlyphRange Prefix { get; init; }
    public required GlyphRange Body { get; init; }
    public required GlyphRange Suffix { get; init; }
    public int? SeparatorIndex { get; init; }
    public required int CharacterCount { get; init; }
    public bool ShouldExport => CharacterCount != 0;
    public required bool NeedsPlaceholders { get; init; }
    public required IReadOnlyList<PageName> Names { get; init; }
}

public static class TextPageSegmenter
{
    public static IReadOnlyList<TextPageSegment> Split(TpWord text)
    {
        var result = new List<TextPageSegment>();
        var start = 0;
        for (var i = 0; i <= text.Glyphs.Count; i++)
        {
            var atEnd = i == text.Glyphs.Count;
            if (!atEnd && text.Glyphs[i] is not ReturnGlyph { Kind: TextBreak.Page or TextBreak.Clear }) continue;
            var first = i;
            var last = i;
            var characters = 0;
            for (var j = start; j < i; j++)
            {
                var glyph = text.Glyphs[j];
                if (glyph is CharacterGlyph) characters++;
                if (glyph is CharacterGlyph or ImageGlyph or VariableGlyph { IsHistory: false })
                {
                    if (first == i) first = j;
                    last = j + 1;
                }
            }
            var placeholders = false;
            for (var j = first; j < last; j++)
                if (text.Glyphs[j] is not CharacterGlyph and not ReturnGlyph { Kind: TextBreak.Line }) placeholders = true;
            result.Add(new TextPageSegment
            {
                Index = result.Count, Range = new(start, i), Prefix = new(start, first), Body = new(first, last), Suffix = new(last, i),
                SeparatorIndex = atEnd ? null : i, CharacterCount = characters, NeedsPlaceholders = placeholders,
                Names = FindNames(text.Glyphs, start, first, i)
            });
            start = i + 1;
        }
        return result;
    }

    private static IReadOnlyList<PageName> FindNames(IReadOnlyList<Glyph> glyphs, int start, int bodyStart, int end)
    {
        var historyKeys = new List<string>();
        var invalid = false;
        for (var i = start; i < end; i++)
        {
            if (glyphs[i] is not VariableGlyph { IsHistory: true, Expression: { } expression }) continue;
            try { historyKeys.AddRange(FindHistoryNameKeys(expression.Text)); }
            catch (ExpressionLexException) { invalid = true; }
        }
        var names = new List<PageName>();
        for (var i = start; i < bodyStart; i++)
        {
            if (glyphs[i] is not EventGlyph { Name: "NAMELABEL" } e || e.GetParameter(1).Length == 0) continue;
            var key = e.GetParameter(1);
            var check = historyKeys.Contains(key, StringComparer.OrdinalIgnoreCase) ? NameCrossCheck.Match
                : invalid ? NameCrossCheck.InvalidHistoryExpression
                : historyKeys.Count == 0 ? NameCrossCheck.MissingHistoryExpression : NameCrossCheck.Mismatch;
            names.Add(new(key, i, check, historyKeys.ToArray()));
        }
        return names;
    }

    /// <summary>Finds literal third arguments to DBDirectGetStr, preserving directory separators.</summary>
    public static IEnumerable<string> FindHistoryNameKeys(string expression)
    {
        var tokens = ExpressionLexer.Tokenize(expression);
        for (var i = 0; i + 6 < tokens.Count; i++)
        {
            if (tokens[i].Kind != ExpressionTokenKind.Identifier || !tokens[i].Value.Equals("DBDirectGetStr", StringComparison.OrdinalIgnoreCase)
                || tokens[i + 1].Kind != ExpressionTokenKind.LeftParenthesis) continue;
            // The name-table key is the third argument. Do not treat strings in nested calls as arguments.
            var depth = 0;
            var argument = 0;
            for (var j = i + 2; j < tokens.Count; j++)
            {
                var token = tokens[j];
                if (token.Kind == ExpressionTokenKind.RightParenthesis && depth == 0) break;
                if (token.Kind == ExpressionTokenKind.LeftParenthesis) depth++;
                if (token.Kind == ExpressionTokenKind.RightParenthesis) depth--;
                if (token.Kind == ExpressionTokenKind.Comma && depth == 0) argument++;
                if (argument == 2 && depth == 0 && token.Kind == ExpressionTokenKind.String)
                {
                    var key = token.Value.Replace('/', '\\');
                    yield return key.EndsWith(".gal", StringComparison.OrdinalIgnoreCase) ? key[..^4] : key;
                    break;
                }
            }
        }
    }
}
