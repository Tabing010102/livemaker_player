using System.Globalization;
using System.Text;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Expressions;

/// <summary>Pratt parser emitting the same three-address operations used by compiled LiveParser.</summary>
public sealed class ExpressionParser
{
    private readonly IReadOnlyList<ExpressionToken> tokens;
    private readonly LiveParser result = new();
    private int position;
    private int nextTemporary;
    private ExpressionParser(string source) => tokens = ExpressionLexer.Tokenize(source);
    public static LiveParser Parse(string source)
    {
        var parser = new ExpressionParser(source);
        if (parser.Current.Kind == ExpressionTokenKind.End) return parser.result;
        var value = parser.Expression(0);
        if (parser.Current.Kind != ExpressionTokenKind.End) throw parser.Error("Unexpected token");
        parser.Emit(OperatorType.Assign, [value], "____arg");
        return parser.result;
    }
    private ExpressionToken Current => tokens[position];
    private ExpressionLexException Error(string message) => new(message, Current.Start);
    private static LsbString Text(string text) => LsbString.FromText(text, Encoding.UTF8);
    private Operand Emit(OperatorType op, IEnumerable<Operand> operands, string? name = null, CalcFunction? function = null)
    {
        name ??= "____text" + (nextTemporary++).ToString(CultureInfo.InvariantCulture);
        var operation = new ParserOperation { Operator = op, Result = Text(name), Function = function };
        operation.Operands.AddRange(operands);
        result.Operations.Add(operation);
        return new Operand.Variable(Text(name));
    }
    private Operand Expression(int minimum)
    {
        var left = Prefix();
        while (Current.Kind == ExpressionTokenKind.Operator && Binary(Current.Text) is { } binary && binary.Precedence >= minimum)
        {
            position++;
            var right = Expression(binary.Precedence + (binary.Operator == OperatorType.Assign ? 0 : 1));
            if (binary.Operator == OperatorType.Assign)
            {
                if (left is not Operand.Variable variable) throw Error("Assignment requires a variable");
                // Direct destinations determine numeric arithmetic type in the native evaluator.
                if (right is Operand.Variable temporary && temporary.Name.Text.StartsWith("____text", StringComparison.Ordinal)
                    && result.Operations.LastOrDefault() is { Operator: not OperatorType.ArrayAccess } last
                    && last.Result.Text == temporary.Name.Text)
                {
                    last.Result.Text = variable.Name.Text;
                    left = variable;
                }
                else left = Emit(OperatorType.Assign, [right], variable.Name.Text);
            }
            else left = Emit(binary.Operator, [left, right]);
        }
        return left;
    }
    private Operand Prefix()
    {
        var token = Current;
        position++;
        Operand value;
        switch (token.Kind)
        {
            case ExpressionTokenKind.String: value = new Operand.String(Text(token.Value)); break;
            case ExpressionTokenKind.Number:
                if (token.Text.StartsWith('$') || token.Text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    value = new Operand.Integer(LmValue.ParseInt(token.Text, 0));
                else if (token.Text.IndexOfAny(['.', 'e', 'E']) >= 0)
                    value = new Operand.Float(Extended80.FromDouble(double.Parse(token.Text, CultureInfo.InvariantCulture)));
                else value = new Operand.Integer(unchecked((int)uint.Parse(token.Text, CultureInfo.InvariantCulture)));
                break;
            case ExpressionTokenKind.LeftParenthesis:
                value = Expression(0); Expect(ExpressionTokenKind.RightParenthesis); break;
            case ExpressionTokenKind.Operator when token.Text is "+" or "-" or "!" or "~":
                var operand = Expression(10);
                value = token.Text switch
                {
                    "+" => operand, "-" => Emit(OperatorType.Minus, [new Operand.Integer(0), operand]),
                    "~" => Emit(OperatorType.Xor, [operand, new Operand.Integer(-1)]),
                    _ => Emit(OperatorType.Function, [operand], function: CalcFunction.Not)
                };
                break;
            case ExpressionTokenKind.Identifier:
            case ExpressionTokenKind.SystemVariable:
                if (token.Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) value = new Operand.Boolean(1);
                else if (token.Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) value = new Operand.Boolean(0);
                else if (Current.Kind == ExpressionTokenKind.LeftParenthesis)
                {
                    if (!Enum.TryParse<CalcFunction>(token.Text, true, out var function)) throw Error($"Unknown function '{token.Text}'");
                    position++;
                    value = Emit(OperatorType.Function, Arguments(ExpressionTokenKind.RightParenthesis), function: function);
                }
                else value = new Operand.Variable(Text(token.Text));
                break;
            default: throw Error("Expected an expression");
        }
        while (Current.Kind == ExpressionTokenKind.LeftBracket)
        {
            position++;
            value = Emit(OperatorType.ArrayAccess, new[] { value }.Concat(Arguments(ExpressionTokenKind.RightBracket)));
        }
        return value;
    }
    private List<Operand> Arguments(ExpressionTokenKind close)
    {
        var arguments = new List<Operand>();
        if (Current.Kind != close)
        {
            do
            {
                arguments.Add(Expression(0));
                if (Current.Kind != ExpressionTokenKind.Comma) break;
                position++;
            } while (true);
        }
        Expect(close);
        return arguments;
    }
    private void Expect(ExpressionTokenKind kind)
    {
        if (Current.Kind != kind) throw Error($"Expected {kind}");
        position++;
    }
    private static (OperatorType Operator, int Precedence)? Binary(string text) => text switch
    {
        "=" => (OperatorType.Assign, 0), "|" or "||" => (OperatorType.Or, 1), "^" => (OperatorType.Xor, 2),
        "&" or "&&" => (OperatorType.And, 3), "==" => (OperatorType.Equal, 4), "<>" or "!=" => (OperatorType.NotEqual, 4),
        ">" => (OperatorType.Greater, 5), "<" => (OperatorType.Less, 5), ">=" => (OperatorType.GreaterOrEqual, 5), "<=" => (OperatorType.LessOrEqual, 5),
        "<<" => (OperatorType.ShiftLeft, 6), ">>" => (OperatorType.ShiftRight, 6),
        "+" => (OperatorType.Plus, 7), "-" => (OperatorType.Minus, 7), "++" => (OperatorType.Concat, 7),
        "*" => (OperatorType.Multiply, 8), "/" => (OperatorType.Divide, 8), "%" => (OperatorType.Modulo, 8), _ => null
    };
}
