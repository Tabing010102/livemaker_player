namespace LiveMaker.Core.Formats.Lsb.Survey;

/// <summary>Tracks literals and symbolic property IDs assigned to compiler temporaries; never executes code.</summary>
internal sealed class LiteralAssignments(bool keepPropertySymbols = false)
{
    private readonly Dictionary<string, Operand> values = new(StringComparer.Ordinal);

    public Operand? Resolve(Operand operand)
    {
        if (operand is not Operand.Variable variable) return operand;
        if (values.TryGetValue(variable.Name.Text, out var value)) return value;
        return variable.Name.Text.StartsWith("PR_", StringComparison.Ordinal)
            && Enum.TryParse<PropertyType>(variable.Name.Text, out var property) && Enum.IsDefined(property)
            ? keepPropertySymbols ? operand : new Operand.Integer((int)property) : null;
    }

    public void Observe(ParserOperation operation)
    {
        var value = operation.Operator == OperatorType.Assign && operation.Operands.Count == 1
            ? Resolve(operation.Operands[0]) : null;
        values.Remove(operation.Result.Text);
        if (value is not null && operation.Result.Text.StartsWith("____", StringComparison.Ordinal))
            values[operation.Result.Text] = value;
    }

    public static Operand? Result(LiveParser expression, bool keepPropertySymbols = false)
    {
        var tracker = new LiteralAssignments(keepPropertySymbols);
        Operand? result = null;
        foreach (var operation in expression.Operations)
        {
            result = operation.Operator == OperatorType.Assign && operation.Operands.Count == 1
                ? tracker.Resolve(operation.Operands[0]) : null;
            tracker.Observe(operation);
        }
        return result;
    }
}
