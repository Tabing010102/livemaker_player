using System.Globalization;

namespace LiveMaker.Core.Formats.Lsb;

public abstract record Operand(OperandType Type)
{
    public sealed record Variable(LsbString Name) : Operand(OperandType.Variable);
    public sealed record Integer(int Value) : Operand(OperandType.Integer);
    public sealed record Float(Extended80 Value) : Operand(OperandType.Float);
    public sealed record Boolean(byte RawValue) : Operand(OperandType.Boolean)
    {
        public bool Value => RawValue != 0;
    }
    public sealed record String(LsbString Value) : Operand(OperandType.String);

    internal static Operand Read(LsbBinaryReader reader) => ReadValue(reader, (OperandType)reader.Byte());

    internal static Operand ReadValue(LsbBinaryReader reader, OperandType type) => type switch
    {
        OperandType.Variable => new Variable(reader.String()),
        OperandType.Integer => new Integer(reader.Int32()),
        OperandType.Float => new Float(new Extended80(reader.Take(10).Span)),
        OperandType.Boolean => new Boolean(reader.Byte()),
        OperandType.String => new String(reader.String()),
        _ => throw new InvalidDataException($"Unknown operand type {(byte)type} at {reader.Position}.")
    };

    internal void Write(BinaryWriter writer)
    {
        writer.Write((byte)Type);
        switch (this)
        {
            case Variable v: v.Name.Write(writer); break;
            case Integer i: writer.Write(i.Value); break;
            case Float f: writer.Write(f.Value.RawBytes.Span); break;
            case Boolean b: writer.Write(b.RawValue); break;
            case String s: s.Value.Write(writer); break;
        }
    }

    public string Render(bool showStrings = true) => this switch
    {
        Variable v => Escape(v.Name.Text),
        Integer i => i.Value.ToString(CultureInfo.InvariantCulture),
        Float f => f.Value.Value.ToString("R", CultureInfo.InvariantCulture),
        Boolean b => b.Value ? "TRUE" : "FALSE",
        String s => showStrings ? $"\"{Escape(s.Value.Text)}\"" : $"<string:{s.Value.Text.Length}>",
        _ => throw new InvalidOperationException()
    };

    public static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\x01", "\\x01", StringComparison.Ordinal);
}

public sealed class ParserOperation
{
    public OperatorType Operator { get; set; }
    public required LsbString Result { get; init; }
    public CalcFunction? Function { get; set; }
    public List<Operand> Operands { get; } = [];
}

/// <summary>Compiled three-address code, in on-disk execution order.</summary>
public sealed class LiveParser
{
    public List<ParserOperation> Operations { get; } = [];

    internal static LiveParser Read(LsbBinaryReader reader)
    {
        var parser = new LiveParser();
        var count = reader.Count(9);
        for (var i = 0; i < count; i++)
        {
            var operation = new ParserOperation { Operator = (OperatorType)reader.Byte(), Result = reader.String() };
            if (operation.Operator > OperatorType.NotEqual)
            {
                throw new InvalidDataException($"Unknown LiveParser operator {operation.Operator}.");
            }
            var operands = reader.Count();
            if (operation.Operator == OperatorType.Function)
            {
                operation.Function = (CalcFunction)reader.Byte();
            }
            for (var j = 0; j < operands; j++) operation.Operands.Add(Operand.Read(reader));
            parser.Operations.Add(operation);
        }
        return parser;
    }

    internal void Write(BinaryWriter writer)
    {
        writer.Write((uint)Operations.Count);
        foreach (var operation in Operations)
        {
            writer.Write((byte)operation.Operator);
            operation.Result.Write(writer);
            writer.Write((uint)operation.Operands.Count);
            if (operation.Operator == OperatorType.Function)
            {
                writer.Write((byte)(operation.Function ?? throw new InvalidDataException("Function operation has no function ID.")));
            }
            foreach (var operand in operation.Operands) operand.Write(writer);
        }
    }

    public string Render(bool showStrings = true) => string.Join("; ", Operations.Select(op =>
        $"{Operand.Escape(op.Result.Text)} = {op.Function?.ToString() ?? op.Operator.ToString()}({string.Join(", ", op.Operands.Select(p => p.Render(showStrings)))})"));
}
