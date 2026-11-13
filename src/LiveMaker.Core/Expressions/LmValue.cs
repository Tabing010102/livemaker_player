using System.Globalization;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Expressions;

/// <summary>A runtime scalar. Extended80 is approximated by double during execution only.</summary>
public readonly record struct LmValue
{
    public OperandType Type { get; }
    private readonly double number;
    private readonly string? text;
    private LmValue(OperandType type, double number, string? text = null) { Type = type; this.number = number; this.text = text; }
    public static LmValue From(int value) => new(OperandType.Integer, value);
    public static LmValue From(double value) => new(OperandType.Float, value);
    public static LmValue From(bool value) => new(OperandType.Boolean, value ? 1 : 0);
    public static LmValue From(string value) => new(OperandType.String, 0, value);
    public static LmValue Zero => From(0);
    public static LmValue Empty => From("");
    public int AsInt() => Type == OperandType.String ? ParseInt(text ?? "", 0) : unchecked((int)Math.Truncate(number));
    public double AsFloat() => Type == OperandType.String
        ? double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : ParseInt(text ?? "", 0)
        : number;
    public bool AsBool() => Type == OperandType.String
        ? string.Equals(text, "TRUE", StringComparison.Ordinal) || ParseInt(text ?? "", 0) != 0
        : number != 0;
    public string AsString() => Type switch
    {
        OperandType.String => text ?? "",
        OperandType.Boolean => number != 0 ? "TRUE" : "FALSE",
        OperandType.Float => number.ToString("G15", CultureInfo.InvariantCulture),
        _ => AsInt().ToString(CultureInfo.InvariantCulture)
    };
    public LmValue ConvertTo(OperandType type) => type switch
    {
        OperandType.Integer => From(AsInt()), OperandType.Float => From(AsFloat()),
        OperandType.Boolean => From(AsBool()), OperandType.String => From(AsString()), _ => this
    };
    public static LmValue Default(OperandType type) => type == OperandType.String ? Empty : Zero.ConvertTo(type);
    public static int ParseInt(string value, int fallback)
    {
        value = value.Trim();
        if (value.StartsWith('$')) return int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : fallback;
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return int.TryParse(value.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex2) ? hex2 : fallback;
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer) ? integer : fallback;
    }
    public static LmValue FromOperand(Operand operand) => operand switch
    {
        Operand.Integer i => From(i.Value), Operand.Float f => From(f.Value.Value), Operand.Boolean b => From(b.Value),
        Operand.String s => From(s.Value.Text), _ => throw new ArgumentException("A variable operand needs an execution context.", nameof(operand))
    };
    public override string ToString() => AsString();
    public static implicit operator LmValue(int value) => From(value);
    public static implicit operator LmValue(double value) => From(value);
    public static implicit operator LmValue(bool value) => From(value);
    public static implicit operator LmValue(string value) => From(value);
}

public sealed class ExpressionEvaluationException(string message) : Exception(message);
