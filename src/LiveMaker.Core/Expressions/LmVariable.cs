using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Expressions;

public sealed class LmVariable(OperandType type)
{
    private LmValue[] values = [LmValue.Default(type)];
    private int[] dimensions = [1];
    private ElementLocks? locks;
    public OperandType Type { get; } = type;
    public IReadOnlyList<LmValue> Values => values;
    public IReadOnlyList<int> Dimensions => dimensions;
    public bool IsArray { get; private set; }
    public int Count => values.Length;
    public LmValue Get(int index = 0) => (uint)index < values.Length ? values[index] : LmValue.Default(Type);
    public void Set(LmValue value, int index = 0)
    {
        if ((uint)index >= values.Length) throw new ExpressionEvaluationException($"Array index {index} outside {values.Length} elements.");
        if (locks is not null && locks.ByOffset.TryGetValue(index, out var held)) { held.BlockedWrites++; return; }
        values[index] = value.ConvertTo(Type);
    }
    public void SetScalar(LmValue value) { if (values.Length == 0) Resize(1); Set(value); }
    public int Offset(IReadOnlyList<int> indices)
    {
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
        IsArray = true;
        if (locks is not null) RebindLocks();
    }
    public void Replace(IEnumerable<LmValue> source)
    {
        var copy = source.Select(v => v.ConvertTo(Type)).ToArray();
        if (copy.Length > 1_000_000) throw new ExpressionEvaluationException("Array exceeds execution limit.");
        values = copy; dimensions = [values.Length]; IsArray = true;
        if (locks is not null) RebindLocks();
    }
    internal LmVariable Clone()
    {
        var copy = new LmVariable(Type); copy.CopyFrom(this); return copy;
    }
    internal void CopyFrom(LmVariable source)
    {
        if (Type != source.Type) throw new ArgumentException("Variable types must match.", nameof(source));
        values = source.values.ToArray(); dimensions = source.dimensions.ToArray(); IsArray = source.IsArray;
        if (locks is not null) RebindLocks();
    }

    // Debugger-only, game-thread state. Copies and save snapshots copy values, never these handles.
    public sealed class ElementLock
    {
        internal ElementLock(int[]? indices, LmValue value) { Indices = indices; Value = value; }
        internal int[]? Indices { get; }
        internal LmValue Value { get; }
        internal int Offset { get; set; } = -1;
        public long BlockedWrites { get; internal set; }
    }
    private sealed class ElementLocks
    {
        public readonly HashSet<ElementLock> All = [];
        public readonly Dictionary<int, ElementLock> ByOffset = [];
    }

    /// <summary>Hold a scalar (null) or logical array coordinate, not its current flat offset.</summary>
    public ElementLock Hold(IReadOnlyList<int>? indices, LmValue value)
    {
        if (IsArray != (indices is not null)) throw new ArgumentException("Select a scalar or an array element.", nameof(indices));
        int offset = indices is null ? 0 : Offset(indices);
        var held = new ElementLock(indices?.ToArray(), value.ConvertTo(Type));
        locks ??= new();
        if (!locks.ByOffset.TryAdd(offset, held)) throw new InvalidOperationException("Element is already locked.");
        locks.All.Add(held); held.Offset = offset; values[offset] = held.Value;
        return held;
    }
    public void Release(ElementLock held)
    {
        if (locks is null || !locks.All.Remove(held)) return;
        if (held.Offset >= 0) locks.ByOffset.Remove(held.Offset);
        if (locks.All.Count == 0) locks = null;
    }
    private void RebindLocks()
    {
        locks!.ByOffset.Clear();
        foreach (var held in locks.All)
        {
            held.Offset = -1;
            var indices = held.Indices;
            if (IsArray != (indices is not null) || indices is not null && indices.Length != dimensions.Length) continue;
            int offset = 0;
            if (indices is not null) for (int i = 0; i < indices.Length; i++)
            {
                if ((uint)indices[i] >= dimensions[i]) { offset = -1; break; }
                offset = offset * dimensions[i] + indices[i];
            }
            if ((uint)offset >= values.Length) continue;
            locks.ByOffset.Add(offset, held); held.Offset = offset;
            if (values[offset] != held.Value) { values[offset] = held.Value; held.BlockedWrites++; }
        }
    }
}

/// <summary>Preserves lvalues, including array elements and writable system variables.</summary>
public sealed class ValueReference(Func<LmValue> get, Action<LmValue>? set = null, LmVariable? variable = null,
    Func<IReadOnlyList<int>, ValueReference>? element = null)
{
    public LmVariable? Variable { get; } = variable;
    public bool CanWrite => set is not null;
    public LmValue Value => get();
    public void Set(LmValue value) { if (set is null) throw new ExpressionEvaluationException("Value is read-only."); set(value); }
    internal ValueReference ElementFromOperands(ReadOnlySpan<FunctionArgument> operands)
    {
        // A custom element reference may capture the indices after returning.
        var indices = new int[operands.Length];
        for (int i = 0; i < operands.Length; i++) indices[i] = operands[i].Value.AsInt();
        return Element(indices);
    }
    public ValueReference Element(IReadOnlyList<int> indices)
    {
        if (element is not null) return element(indices);
        if (Variable is not { } array) throw new ExpressionEvaluationException("Value is not an array.");
        var index = array.Offset(indices);
        if ((uint)index >= array.Count) throw new ExpressionEvaluationException($"Array index {index} outside {array.Count} elements.");
        return For(array, index);
    }
    public static ValueReference For(LmVariable variable, int? index = null) => new(() => variable.Get(index ?? 0),
        v => { if (index is { } elementIndex) variable.Set(v, elementIndex); else variable.SetScalar(v); }, variable);
}

public readonly record struct FunctionArgument(LmValue Scalar, ValueReference? Reference = null)
{
    public LmValue Value => Reference?.Value ?? Scalar;
    public IReadOnlyList<LmValue> Values => Reference?.Variable?.Values ?? [Value];
    public LmVariable RequireArray() => Reference is { CanWrite: true, Variable: { } array } ? array
        : throw new ExpressionEvaluationException("Function requires a writable variable argument.");
    public void Set(LmValue value) => (Reference ?? throw new ExpressionEvaluationException("Function requires a writable argument.")).Set(value);
}
