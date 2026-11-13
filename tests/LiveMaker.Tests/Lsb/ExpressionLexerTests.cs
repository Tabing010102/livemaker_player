using LiveMaker.Core.Expressions;

namespace LiveMaker.Tests.Lsb;

public sealed class ExpressionLexerTests
{
    [Fact]
    public void RecognizesCallsWithoutCountingQuotedNames()
    {
        const string expression = "DBDirectGetStr(\"DB\", \"画像\", \"モブ\\301.gal\", FALSE, FALSE, \"文字列\", IntToStr(Max(1,2))) ++ \"Fake()\"";
        Assert.Equal(new[] { "DBDirectGetStr", "IntToStr", "Max" }, ExpressionLexer.FindFunctionCalls(expression).Select(t => t.Value));
        var key = ExpressionLexer.Tokenize(expression).Single(t => t.Kind == ExpressionTokenKind.String && t.Value.EndsWith(".gal", StringComparison.Ordinal));
        Assert.Equal(@"モブ\301.gal", key.Value);
        Assert.Equal(expression.Substring(key.Start, key.Length), key.Text);
    }

    [Fact]
    public void Q13EscapesAreCharacterBasedAndNewlineIsCrLf()
    {
        var literal = "\"ソ表\\n\\\\\\\"\\301\\q\\r\\t\"";
        var token = ExpressionLexer.Tokenize(literal)[0];
        Assert.Equal("ソ表\r\n\\\"\\301\\q\\r\\t", token.Value);
    }

    [Fact]
    public void NumericAndOperatorTokensKeepSpans()
    {
        const string source = "@ParamStr[0] == 変数 ++ (-12.5e+2 + $ff + 0x2A + .5) >= 3 & 7 << 2";
        var tokens = ExpressionLexer.Tokenize(source);
        Assert.Equal(ExpressionTokenKind.SystemVariable, tokens[0].Kind);
        Assert.Equal(new[] { "0", "12.5e+2", "$ff", "0x2A", ".5", "3", "7", "2" }, tokens.Where(t => t.Kind == ExpressionTokenKind.Number).Select(t => t.Text));
        Assert.Equal(new[] { "==", "++", "-", "+", "+", "+", ">=", "&", "<<" }, tokens.Where(t => t.Kind == ExpressionTokenKind.Operator).Select(t => t.Text));
        Assert.All(tokens, t => Assert.Equal(t.Text, source.Substring(t.Start, t.Length)));
    }

    [Theory]
    [InlineData("\"unfinished")]
    [InlineData("1e+")]
    [InlineData("$")]
    [InlineData("@")]
    public void InvalidTokensHaveSourcePositions(string source)
    {
        Assert.InRange(Assert.Throws<ExpressionLexException>(() => ExpressionLexer.Tokenize(source)).Position, 0, source.Length);
    }
}
