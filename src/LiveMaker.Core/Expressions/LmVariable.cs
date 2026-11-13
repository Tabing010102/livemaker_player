using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Expressions;

public sealed class LmVariable(OperandType type)
{
    private LmValue[] values = [LmValue.Default(type)];
    private int[] dimensions = [1];
    public OperandType Type { get; } = type;
    public IReadOnlyList<LmValue> Values => values;
    public IReadOnlyList<int> Dimensions => dimensions;
    public int Count => values.Length;
    public LmValue Get(int index = 0) => (uint)index < values.Length ? values[index] : LmValue.Default(Type);
    public void Set(LmValue value, int index = 0)
    {
        if ((uint)index >= values.Length) throw new ExpressionEvaluationException($"Array index {index} outside {values.Length} elements.");
        values[index] = value.ConvertTo(Type);
    }
    public void SetScalar(LmValue value) { if (values.Length == 0) Resize(1); Set(value); }
    public int Offset(IReadOnlyList<int> indices)
    {
        if (indices.Count == 1) return indices[0];
        if (indices.Count != dimensions.Length) throw new ExpressionEvaluationException("Array rank mismatch.");
        var offset = 0;
        for (var i = 0; i < indices.Count; i++)
        {
            if ((uint)indices[i] >= dimensions[i]) throw new ExpressionEvaluationException("Array index out of range.");
            offset = checked(offset * dimensions[i] + indices[i]);
        }
        return offset;
    }
    public void Resize(params int[] sizes)
    {
        if (sizes.Length == 0 || sizes.Any(n => n < 0)) throw new ExpressionEvaluationException("Invalid array dimensions.");
        long count = 1;
        foreach (var size in sizes) { count *= size; if (count > 1_000_000) throw new ExpressionEvaluationException("Array exceeds execution limit."); }
        var resized = Enumerable.Repeat(LmValue.Default(Type), (int)count).ToArray();
        Array.Copy(values, resized, Math.Min(values.Length, resized.Length));
        values = resized;
        dimensions = sizes.ToArray();
    }
    public void Replace(IEnumerable<LmValue> source)
    {
        var copy = source.Select(v => v.ConvertTo(Type)).ToArray();
        if (copy.Length > 1_000_000) throw new ExpressionEvaluationException("Array exceeds execution limit.");
        values = copy; dimensions = [values.Length];
    }
}

/// <summary>Preserves lvalues, including array elements and writable system variables.</summary>
public sealed class ValueReference(Func<LmValue> get, Action<LmValue>? set = null, LmVariable? variable = null,
    Func<IReadOnlyList<int>, ValueReference>? element = null)
{
    public LmVariable? Variable { get; } = variable;
    public LmValue Value => get();
    public void Set(LmValue value) { if (set is null) throw new ExpressionEvaluationException("Value is read-only."); set(value); }
    public ValueReference Element(IReadOnlyList<int> indices) => element is not null ? element(indices)
        : Variable is { } array ? For(array, array.Offset(indices)) : throw new ExpressionEvaluationException("Value is not an array.");
    public static ValueReference For(LmVariable variable, int? index = null) => new(() => variable.Get(index ?? 0),
        v => { if (index is { } elementIndex) variable.Set(v, elementIndex); else variable.SetScalar(v); }, variable);
}

public readonly record struct FunctionArgument(LmValue Scalar, ValueReference? Reference = null)
{
    public LmValue Value => Reference?.Value ?? Scalar;
    public IReadOnlyList<LmValue> Values => Reference?.Variable?.Values ?? [Value];
    public LmVariable RequireArray() => Reference?.Variable ?? throw new ExpressionEvaluationException("Function requires a variable argument.");
    public void Set(LmValue value) => (Reference ?? throw new ExpressionEvaluationException("Function requires a writable argument.")).Set(value);
}
