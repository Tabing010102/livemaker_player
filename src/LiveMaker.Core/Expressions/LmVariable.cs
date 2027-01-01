using System.Buffers;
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
    internal int Offset(ReadOnlySpan<TempSlot> indices)
    {
        // Index getters can throw or resize the array. Read all of them before checking its shape.
        if (indices.Length == 1)
        {
            int index = indices[0].Value.AsInt();
            if (dimensions.Length != 1) throw new ExpressionEvaluationException("Array rank mismatch.");
            return AppendIndex(0, 0, index);
        }
        int[]? rented = null;
        Span<int> coordinates = indices.Length <= 16 ? stackalloc int[indices.Length] : (rented = ArrayPool<int>.Shared.Rent(indices.Length));
        try
        {
            for (int i = 0; i < indices.Length; i++) coordinates[i] = indices[i].Value.AsInt();
            if (indices.Length != dimensions.Length) throw new ExpressionEvaluationException("Array rank mismatch.");
            int offset = 0;
            for (int i = 0; i < indices.Length; i++) offset = AppendIndex(offset, i, coordinates[i]);
            return offset;
        }
        finally { if (rented is not null) ArrayPool<int>.Shared.Return(rented); }
    }
    private int AppendIndex(int offset, int dimension, int index)
    {
        if ((uint)index >= dimensions[dimension]) throw new ExpressionEvaluationException("Array index out of range.");
        return checked(offset * dimensions[dimension] + index);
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
public sealed class ValueReference
{
    private readonly Func<LmValue>? get;
    private readonly Action<LmValue>? set;
    private readonly Func<IReadOnlyList<int>, ValueReference>? element;
    private readonly int directIndex;
    private readonly LmValue constant;
    public ValueReference(Func<LmValue> get, Action<LmValue>? set = null, LmVariable? variable = null,
        Func<IReadOnlyList<int>, ValueReference>? element = null)
    {
        this.get = get; this.set = set; Variable = variable; this.element = element;
    }
    private ValueReference(LmVariable variable, int index) { Variable = variable; directIndex = index; }
    private ValueReference(LmValue value) => constant = value;
    public static ValueReference For(LmVariable variable, int? index = null) => new(variable, index ?? -1);
    public static ValueReference Constant(LmValue value) => new(value);
    public LmVariable? Variable { get; }
    public bool CanWrite => get is null ? Variable is not null : set is not null;
    public LmValue Value => get is not null ? get() : Variable?.Get(directIndex == -1 ? 0 : directIndex) ?? constant;
    public void Set(LmValue value)
    {
        if (get is null && Variable is { } variable)
        {
            if (directIndex == -1) variable.SetScalar(value); else variable.Set(value, directIndex);
        }
        else if (set is not null) set(value);
        else throw new ExpressionEvaluationException("Value is read-only.");
    }
    internal TempSlot ElementFromOperands(ReadOnlySpan<TempSlot> operands)
    {
        if (element is null && Variable is { } array) return TempSlot.Element(array, operands);
        // A custom element reference may capture the indices after returning.
        var indices = new int[operands.Length];
        for (int i = 0; i < operands.Length; i++) indices[i] = operands[i].Value.AsInt();
        return new(Element(indices));
    }
    public ValueReference Element(IReadOnlyList<int> indices)
    {
        if (element is not null) return element(indices);
        if (Variable is not { } array) throw new ExpressionEvaluationException("Value is not an array.");
        var index = array.Offset(indices);
        if ((uint)index >= array.Count) throw new ExpressionEvaluationException($"Array index {index} outside {array.Count} elements.");
        return For(array, index);
    }
}

public readonly record struct FunctionArgument(LmValue Scalar, ValueReference? Reference = null)
{
    public LmValue Value => Reference?.Value ?? Scalar;
    public IReadOnlyList<LmValue> Values => Reference?.Variable?.Values ?? [Value];
    public LmVariable RequireArray() => Reference is { CanWrite: true, Variable: { } array } ? array
        : throw new ExpressionEvaluationException("Function requires a writable variable argument.");
    public void Set(LmValue value) => (Reference ?? throw new ExpressionEvaluationException("Function requires a writable argument.")).Set(value);
}
