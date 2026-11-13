using System.Text;

namespace LiveMaker.Core.Expressions;

public enum ExpressionTokenKind
{
    Identifier, SystemVariable, Number, String, Operator, LeftParenthesis, RightParenthesis,
    LeftBracket, RightBracket, Comma, End
}

/// <summary>Offsets and lengths are UTF-16 indices into the original expression; Value decodes string escapes.</summary>
public sealed record ExpressionToken(ExpressionTokenKind Kind, int Start, int Length, string Text, string Value);

public sealed class ExpressionLexException(string message, int position) : FormatException($"{message} at character {position}.")
{
    public int Position { get; } = position;
}

/// <summary>Lexical layer only. Only \n, \\ and \" are escapes; \n produces CRLF (Q13).</summary>
public static class ExpressionLexer
{
    public static IReadOnlyList<ExpressionToken> Tokenize(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var tokens = new List<ExpressionToken>();
        var p = 0;
        while (p < source.Length)
        {
            if (char.IsWhiteSpace(source[p])) { p++; continue; }
            var start = p;
            var ch = source[p++];
            ExpressionTokenKind kind;
            string? value = null;
            if (ch == '"')
            {
                kind = ExpressionTokenKind.String;
                var text = new StringBuilder();
                var closed = false;
                while (p < source.Length)
                {
                    ch = source[p++];
                    if (ch == '"') { closed = true; break; }
                    if (ch == '\\' && p < source.Length)
                    {
                        var next = source[p];
                        if (next is 'n' or '\\' or '"')
                        {
                            if (next == 'n') text.Append("\r\n"); else text.Append(next);
                            p++;
                            continue;
                        }
                    }
                    text.Append(ch);
                }
                if (!closed) throw new ExpressionLexException("Unterminated string literal", start);
                value = text.ToString();
            }
            else if (char.IsAsciiDigit(ch) || ch == '$' || (ch == '.' && p < source.Length && char.IsAsciiDigit(source[p])))
            {
                kind = ExpressionTokenKind.Number;
                if (ch == '$' || (ch == '0' && p < source.Length && source[p] is 'x' or 'X'))
                {
                    if (ch == '0') p++;
                    var digits = p;
                    while (p < source.Length && char.IsAsciiHexDigit(source[p])) p++;
                    if (p == digits) throw new ExpressionLexException("Expected hexadecimal digits", p);
                }
                else
                {
                    while (p < source.Length && char.IsAsciiDigit(source[p])) p++;
                    if (ch != '.' && p < source.Length && source[p] == '.')
                    {
                        p++;
                        while (p < source.Length && char.IsAsciiDigit(source[p])) p++;
                    }
                    if (p < source.Length && source[p] is 'e' or 'E')
                    {
                        p++;
                        if (p < source.Length && source[p] is '+' or '-') p++;
                        var digits = p;
                        while (p < source.Length && char.IsAsciiDigit(source[p])) p++;
                        if (p == digits) throw new ExpressionLexException("Expected exponent digits", p);
                    }
                }
            }
            else if (IsIdentifierStart(ch) || ch == '@')
            {
                kind = ch == '@' ? ExpressionTokenKind.SystemVariable : ExpressionTokenKind.Identifier;
                if (ch == '@' && (p == source.Length || !IsIdentifierPart(source[p])))
                    throw new ExpressionLexException("Expected system variable name", p);
                while (p < source.Length && IsIdentifierPart(source[p])) p++;
            }
            else
            {
                kind = ch switch
                {
                    '(' => ExpressionTokenKind.LeftParenthesis, ')' => ExpressionTokenKind.RightParenthesis,
                    '[' => ExpressionTokenKind.LeftBracket, ']' => ExpressionTokenKind.RightBracket,
                    ',' => ExpressionTokenKind.Comma,
                    '+' or '-' or '*' or '/' or '%' or '|' or '&' or '^' or '=' or '!' or '<' or '>' or '~' => ExpressionTokenKind.Operator,
                    _ => throw new ExpressionLexException($"Unexpected character U+{(int)ch:X4}", start)
                };
                if (kind == ExpressionTokenKind.Operator && p < source.Length)
                {
                    var pair = source.Substring(start, 2);
                    if (pair is "++" or "==" or "!=" or "<>" or "<=" or ">=" or "<<" or ">>" or "&&" or "||") p++;
                }
            }
            var raw = source[start..p];
            tokens.Add(new(kind, start, p - start, raw, value ?? raw));
        }
        tokens.Add(new(ExpressionTokenKind.End, p, 0, "", ""));
        return tokens;
    }

    /// <summary>Counts lexical call sites, ignoring apparent calls inside string literals.</summary>
    public static IEnumerable<ExpressionToken> FindFunctionCalls(string source)
    {
        var tokens = Tokenize(source);
        for (var i = 0; i + 1 < tokens.Count; i++)
            if (tokens[i].Kind == ExpressionTokenKind.Identifier && tokens[i + 1].Kind == ExpressionTokenKind.LeftParenthesis)
                yield return tokens[i];
    }

    private static bool IsIdentifierStart(char ch) => ch == '_' || char.IsLetter(ch) || ch >= 0x80 && !char.IsWhiteSpace(ch);
    private static bool IsIdentifierPart(char ch) => IsIdentifierStart(ch) || char.IsAsciiDigit(ch);
}
