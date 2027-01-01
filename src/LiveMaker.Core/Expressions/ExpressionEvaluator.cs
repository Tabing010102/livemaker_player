using System.Runtime.CompilerServices;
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
    private readonly EvaluationFrame?[] frames = new EvaluationFrame[64];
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
        if (recursionDepth == frames.Length) throw new ExpressionEvaluationException("Calc recursion limit exceeded.");
        var frame = frames[recursionDepth] ??= new();
        recursionDepth++;
        try { return EvaluateCore(parser, source, frame); }
        finally { frame.Clear(); recursionDepth--; }
    }
    [InlineArray(3)]
    private struct OperandBuffer { private TempSlot first; }

    private ValueReference RequireVariable(string name) => context.Resolve(name)
        ?? throw new ExpressionEvaluationException($"Unknown variable '{name}'.");

    private LmValue EvaluateCore(LiveParser parser, bool source, EvaluationFrame frame)
    {
        OperandBuffer buffer = default;
        var value = LmValue.Zero;
        foreach (var operation in parser.Operations)
        {
            int count = operation.Operands.Count;
            // Only a host call can retain arguments. Publish neither the frame nor its scratch buffer.
            FunctionArgument[]? call = operation.Operator == OperatorType.Function ? new FunctionArgument[count] : null;
            Span<TempSlot> arguments = call is not null ? default : count <= 3 ? buffer[..count] : frame.ExtraOperands(count);
            int firstSlot = -1;
            for (int i = 0; i < count; i++)
            {
                var operand = operation.Operands[i];
                if (operand is Operand.Variable variable)
                {
                    string key = variable.Name.Text;
                    int slot = frame.Find(key);
                    if (i == 0) firstSlot = slot;
                    if (call is not null) call[i] = new(LmValue.Zero, slot < 0 ? RequireVariable(key) : frame[slot].Materialize());
                    else arguments[i] = slot < 0 ? new(RequireVariable(key)) : frame[slot];
                }
                else if (call is not null) call[i] = new(LmValue.FromOperand(operand));
                else arguments[i] = new(LmValue.FromOperand(operand));
            }
            var name = operation.Result.Text;
            int target = frame.Find(name);
            if (operation.Operator == OperatorType.ArrayAccess)
            {
                if (count < 2 || operation.Operands[0] is not Operand.Variable) throw new ExpressionEvaluationException("Invalid array access.");
                // Materialize a scalar base in its own slot so subsequent writes through [0] are visible.
                ref var root = ref (firstSlot < 0 ? ref arguments[0] : ref frame[firstSlot]);
                var element = root.ElementFromOperands(arguments[1..]);
                if (target < 0) frame.Add(name, element); else frame[target] = element;
                value = element.Value;
                continue;
            }
            var destination = target < 0 ? context.Resolve(name) : null;
            if (call is not null)
            {
                FunctionInvoked?.Invoke(operation.Function ?? (CalcFunction)255, source);
                value = context.Invoke(operation.Function ?? (CalcFunction)255, call);
            }
            else
            {
                var a = count > 0 ? arguments[0].Value : LmValue.Zero;
                var b = count > 1 ? arguments[1].Value : LmValue.Zero;
                // Extra operands also ran their getters, including exceptions, before the destination read.
                for (int i = 2; i < count; i++) _ = arguments[i].Value;
                var type = target < 0 ? destination?.Value.Type : frame[target].Value.Type;
                value = Calculate(operation.Operator, a, b, type, concatenate);
            }
            if (target >= 0) { frame[target].Set(value); value = frame[target].Value; }
            else if (destination is not null) { destination.Set(value); value = destination.Value; }
            else if (name.Length == 0 || name.StartsWith("____", StringComparison.Ordinal))
            {
                value = value.ConvertTo(value.Type);
                frame.Add(name, new(value));
            }
            else throw new ExpressionEvaluationException($"Assignment to unknown variable '{name}'.");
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
