using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Expressions;

// A scalar has no observable identity until a function or subscript needs its storage.
// A flat element keeps reading the live array, including after a resize or a blocked write.
internal struct TempSlot
{
    private LmValue scalar;
    private readonly OperandType type;
    private readonly LmVariable? array;
    private readonly int index;
    private readonly ValueReference? reference;

    public TempSlot(LmValue value) { type = value.Type; scalar = value; }
    public TempSlot(ValueReference reference) => this.reference = reference;
    private TempSlot(LmVariable array, int index) { this.array = array; this.index = index; }

    public readonly LmValue Value => reference is not null ? reference.Value : array is not null ? array.Get(index) : scalar;
    public void Set(LmValue value)
    {
        if (reference is not null) reference.Set(value);
        else if (array is not null) array.Set(value, index);
        else scalar = value.ConvertTo(type);
    }
    public ValueReference Materialize()
    {
        if (reference is not null) return reference;
        ValueReference result;
        if (array is not null) result = ValueReference.For(array, index);
        else
        {
            var variable = new LmVariable(type);
            variable.Set(scalar);
            result = ValueReference.For(variable);
        }
        this = new(result);
        return result;
    }
    public TempSlot ElementFromOperands(ReadOnlySpan<TempSlot> indices) => array is not null
        ? Element(array, indices) : Materialize().ElementFromOperands(indices);
    public static TempSlot Element(LmVariable variable, ReadOnlySpan<TempSlot> indices)
    {
        int offset = variable.Offset(indices);
        if ((uint)offset >= variable.Count) throw new ExpressionEvaluationException($"Array index {offset} outside {variable.Count} elements.");
        return new(variable, offset);
    }
}

internal sealed class EvaluationFrame
{
    private const int InlineCount = 8;
    private readonly string[] names = new string[InlineCount];
    private TempSlot[] slots = new TempSlot[InlineCount];
    private Dictionary<string, int>? lookup;
    private int count;
    private TempSlot[] extraOperands = [];
    private int usedOperands;

    public ref TempSlot this[int index] => ref slots[index];
    public int Find(string name)
    {
        if (count > InlineCount) return lookup!.GetValueOrDefault(name, -1);
        for (int i = 0; i < count; i++)
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
    public void Add(string name, TempSlot slot)
    {
        if (count < InlineCount) names[count] = name;
        else
        {
            if (count == InlineCount)
            {
                lookup ??= new(InlineCount * 2, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < InlineCount; i++) lookup.Add(names[i], i);
            }
            lookup!.Add(name, count);
            if (count == slots.Length) Array.Resize(ref slots, count * 2);
        }
        slots[count++] = slot;
    }
    public Span<TempSlot> ExtraOperands(int length)
    {
        if (extraOperands.Length < length) extraOperands = new TempSlot[length];
        usedOperands = Math.Max(usedOperands, length);
        return extraOperands.AsSpan(0, length);
    }
    public void Clear()
    {
        Array.Clear(names, 0, Math.Min(count, InlineCount));
        Array.Clear(slots, 0, count);
        if (count > InlineCount) lookup!.Clear();
        Array.Clear(extraOperands, 0, usedOperands);
        count = usedOperands = 0;
    }
}
