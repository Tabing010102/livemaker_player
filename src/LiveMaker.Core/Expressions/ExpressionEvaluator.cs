using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Expressions;

public interface IExpressionContext
{
    ValueReference? Resolve(string name);
    LmValue Invoke(CalcFunction function, IReadOnlyList<FunctionArgument> arguments);
    string Concat(string left, string right) => left + right;
}

public sealed class ExpressionEvaluator(IExpressionContext context)
{
    private readonly Dictionary<string, LiveParser> textCache = new(StringComparer.Ordinal);
    private readonly Func<string, string, string> concatenate = context.Concat;
    private int recursionDepth;
    public Action<CalcFunction, bool>? FunctionInvoked { get; set; }
    public long TextCacheHits { get; private set; }
    public long TextParseCount { get; private set; }
    public LmValue Evaluate(string source)
    {
        if (!textCache.TryGetValue(source, out var parser))
        {
            parser = ExpressionParser.Parse(source);
            TextParseCount++;
            if (textCache.Count < 4096) textCache[source] = parser;
        }
        else TextCacheHits++;
        return Evaluate(parser, true);
    }
    public LmValue Evaluate(LiveParser parser) => Evaluate(parser, false);
    private LmValue Evaluate(LiveParser parser, bool source)
    {
        if (++recursionDepth > 64) { recursionDepth--; throw new ExpressionEvaluationException("Calc recursion limit exceeded."); }
        try { return EvaluateCore(parser, source); }
        finally { recursionDepth--; }
    }
    private LmValue EvaluateCore(LiveParser parser, bool source)
    {
        var temporaries = new Dictionary<string, ValueReference>(StringComparer.OrdinalIgnoreCase);
        ValueReference? Resolve(string name) => temporaries.GetValueOrDefault(name) ?? context.Resolve(name);
        FunctionArgument Argument(Operand operand) => operand is Operand.Variable variable
            ? new(LmValue.Zero, Resolve(variable.Name.Text) ?? throw new ExpressionEvaluationException($"Unknown variable '{variable.Name.Text}'."))
            : new(LmValue.FromOperand(operand));
        var value = LmValue.Zero;
        foreach (var operation in parser.Operations)
        {
            // Resolve all lvalues first. A host call can retain the arguments or reenter this evaluator.
            int count = operation.Operands.Count;
            FunctionArgument[] arguments = count == 0 ? [] : new FunctionArgument[count];
            for (int i = 0; i < count; i++) arguments[i] = Argument(operation.Operands[i]);
            var name = operation.Result.Text;
            if (operation.Operator == OperatorType.ArrayAccess)
            {
                if (arguments.Length < 2 || arguments[0].Reference is not { } reference) throw new ExpressionEvaluationException("Invalid array access.");
                var element = reference.ElementFromOperands(arguments.AsSpan(1));
                temporaries[name] = element;
                value = element.Value;
                continue;
            }
            var destination = Resolve(name);
            if (operation.Operator == OperatorType.Function)
            {
                FunctionInvoked?.Invoke(operation.Function ?? (CalcFunction)255, source);
                value = context.Invoke(operation.Function ?? (CalcFunction)255, arguments);
            }
            else
            {
                var a = count > 0 ? arguments[0].Value : LmValue.Zero;
                var b = count > 1 ? arguments[1].Value : LmValue.Zero;
                // Extra operands also ran their getters, including exceptions, before the destination read.
                for (int i = 2; i < count; i++) _ = arguments[i].Value;
                value = Calculate(operation.Operator, a, b, destination?.Value.Type, concatenate);
            }
            if (destination is not null) destination.Set(value);
            else if (name.Length == 0 || name.StartsWith("____", StringComparison.Ordinal))
            {
                var temporary = new LmVariable(value.Type); temporary.Set(value);
                temporaries[name] = ValueReference.For(temporary);
            }
            else throw new ExpressionEvaluationException($"Assignment to unknown variable '{name}'.");
            value = temporaries.GetValueOrDefault(name)?.Value ?? destination?.Value ?? value;
        }
        return value;
    }
    public static LmValue Calculate(OperatorType op, IReadOnlyList<LmValue> arguments, OperandType? destination = null, Func<string, string, string>? concatenate = null)
        => Calculate(op, arguments.Count > 0 ? arguments[0] : LmValue.Zero, arguments.Count > 1 ? arguments[1] : LmValue.Zero, destination, concatenate);

    private static LmValue Calculate(OperatorType op, LmValue a, LmValue b, OperandType? destination, Func<string, string, string>? concatenate)
    {
        if (op is OperatorType.None or OperatorType.Assign) return a;
        if (op == OperatorType.Concat || op == OperatorType.Plus && (destination ?? a.Type) == OperandType.String)
            return concatenate?.Invoke(a.AsString(), b.AsString()) ?? a.AsString() + b.AsString();
        if (op is OperatorType.Equal or OperatorType.NotEqual or OperatorType.Greater or OperatorType.Less or OperatorType.GreaterOrEqual or OperatorType.LessOrEqual)
        {
            var comparison = a.Type switch
            {
                OperandType.String => string.Compare(a.AsString(), b.AsString(), StringComparison.Ordinal),
                OperandType.Float => a.AsFloat().CompareTo(b.AsFloat()),
                OperandType.Boolean => a.AsBool().CompareTo(b.AsBool()), _ => a.AsInt().CompareTo(b.AsInt())
            };
            return op switch
            {
                OperatorType.Equal => comparison == 0, OperatorType.NotEqual => comparison != 0, OperatorType.Greater => comparison > 0,
                OperatorType.Less => comparison < 0, OperatorType.GreaterOrEqual => comparison >= 0, _ => comparison <= 0
            };
        }
        var floating = destination == OperandType.Float || destination is null && (a.Type == OperandType.Float || b.Type == OperandType.Float);
        if (floating && op is OperatorType.Plus or OperatorType.Minus or OperatorType.Multiply or OperatorType.Divide)
            return op switch
            {
                OperatorType.Plus => a.AsFloat() + b.AsFloat(), OperatorType.Minus => a.AsFloat() - b.AsFloat(),
                OperatorType.Multiply => a.AsFloat() * b.AsFloat(), _ => b.AsFloat() != 0 ? a.AsFloat() / b.AsFloat() : throw new DivideByZeroException()
            };
        var x = a.AsInt(); var y = b.AsInt();
        return op switch
        {
            OperatorType.Plus => unchecked(x + y), OperatorType.Minus => unchecked(x - y), OperatorType.Multiply => unchecked(x * y),
            OperatorType.Divide => y == -1 && x == int.MinValue ? int.MinValue : x / y,
            OperatorType.Modulo => y == -1 && x == int.MinValue ? 0 : x % y,
            OperatorType.Or => x | y, OperatorType.And => x & y, OperatorType.Xor => x ^ y,
            OperatorType.ShiftLeft => x << y, OperatorType.ShiftRight => unchecked((int)((uint)x >> y)),
            _ => throw new ExpressionEvaluationException($"Unsupported operator {op}.")
        };
    }
}
