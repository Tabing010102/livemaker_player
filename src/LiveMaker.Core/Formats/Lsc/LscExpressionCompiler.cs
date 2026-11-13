using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Formats.Lsc;

/// <summary>Resolves editor constants before passing the shared LiveParser IR to the VM.</summary>
public sealed class LscExpressionCompiler(IReadOnlyDictionary<string, string>? constants = null)
{
    private readonly Dictionary<string, Operand> resolved = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> resolving = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, int> Builtins = new(StringComparer.OrdinalIgnoreCase)
    {
        ["COLOR_NULL"] = -1, ["HA_LEFT"] = 0, ["HA_CENTER"] = 1, ["HA_RIGHT"] = 2,
        ["VA_TOP"] = 0, ["VA_CENTER"] = 1, ["VA_BOTTOM"] = 2,
        ["IM_NONE"] = 0, ["IM_LCLICK"] = 8, ["IM_RCLICK"] = 4, ["IM_CLICK"] = 2, ["IM_ALL"] = 1, ["IM_DONTCARE"] = 3,
        ["FL_STAY"] = 1, ["FL_OUT"] = 0,
        ["WP_NONE"] = 0, ["WP_FADE"] = 1, ["WP_BLINDV"] = 3,
        ["OT_HORIZONTAL"] = 0, ["OT_VERTICAL"] = 1,
        ["MT_NORMAL"] = 0, ["MT_INC"] = 1, ["MT_DEC"] = 2,
        ["FS_BOLD"] = 1, ["FS_ITALIC"] = 2, ["FS_UNDERLINE"] = 4, ["FS_STRIKEOUT"] = 8,
        ["VkmWheelDown"] = 256, ["VkmWheelUp"] = 257,
        ["PR_PARAM1"] = (int)PropertyType.PR_PARAM - 1, ["PR_PADDINGRIGHT"] = (int)PropertyType.PR_PADDING_RIGHT - 1
    };

    public bool IsDefined(string name) => constants?.ContainsKey(name) == true || Builtins.ContainsKey(name) || ExpressionConstants.TryGet(name, out _);

    public LiveParser Compile(string source)
    {
        var parser = ExpressionParser.Parse(source);
        foreach (var operation in parser.Operations)
            for (var i = 0; i < operation.Operands.Count; i++)
                if (operation.Operands[i] is Operand.Variable variable && TryConstant(variable.Name.Text, out var value)) operation.Operands[i] = value;
        return parser;
    }

    public LmValue EvaluateConstant(string source) => new ExpressionEvaluator(new ConstantContext()).Evaluate(Compile(source));

    public static Operand ToOperand(LmValue value) => value.Type switch
    {
        OperandType.Integer => new Operand.Integer(value.AsInt()),
        OperandType.Float => new Operand.Float(Extended80.FromDouble(value.AsFloat())),
        OperandType.Boolean => new Operand.Boolean(value.AsBool() ? (byte)1 : (byte)0),
        _ => new Operand.String(LsbString.FromText(value.AsString(), Encoding.UTF8))
    };

    private bool TryConstant(string name, out Operand value)
    {
        if (resolved.TryGetValue(name, out value!)) return true;
        if (name.Equals("BACKSURFACE", StringComparison.OrdinalIgnoreCase)) { value = new Operand.String(LsbString.FromText("\x01", Encoding.UTF8)); return true; }
        if (constants?.TryGetValue(name, out var source) == true)
        {
            if (!resolving.Add(name)) throw new InvalidDataException($"Circular LPR constant '{name}'.");
            try { value = ToOperand(EvaluateConstant(source)); resolved[name] = value; return true; }
            finally { resolving.Remove(name); }
        }
        if (Builtins.TryGetValue(name, out var number)) { value = new Operand.Integer(number); return true; }
        if (ExpressionConstants.TryGet(name, out var builtin)) { value = ToOperand(builtin); return true; }
        value = null!; return false;
    }

    private sealed class ConstantContext : IExpressionContext
    {
        public ValueReference? Resolve(string name) => null;
        public LmValue Invoke(CalcFunction function, IReadOnlyList<FunctionArgument> arguments) =>
            throw new InvalidDataException($"Function {function} is not a constant expression.");
    }
}
