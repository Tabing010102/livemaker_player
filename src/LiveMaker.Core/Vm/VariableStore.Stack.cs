using LiveMaker.Core.Expressions;

namespace LiveMaker.Core.Vm;

/// <summary>A PushVar group stores values by name, not declarations or call frames.</summary>
public sealed record PushedVariable(string Name, LmVariable Value);

public sealed partial class VariableStore
{
    private readonly List<IReadOnlyList<PushedVariable>> valueStack = [];
    public IReadOnlyList<IReadOnlyList<PushedVariable>> ValueStack => valueStack;

    public void PushValues(IEnumerable<string> names)
    {
        if (valueStack.Count >= 4096) throw new ExpressionEvaluationException("Variable stack limit exceeded.");
        valueStack.Add(names.Select(Find).OfType<VariableEntry>().Select(e => new PushedVariable(e.Name, e.Variable.Clone())).ToArray());
    }

    public void PopValues()
    {
        if (valueStack.Count == 0) return;
        var values = valueStack[^1]; valueStack.RemoveAt(valueStack.Count - 1);
        foreach (var saved in values)
        {
            var entry = Find(saved.Name);
            if (entry is not null && entry.Variable.Type != saved.Value.Type) { Delete(saved.Name); entry = null; }
            var variable = entry?.Variable ?? Declare(saved.Name, saved.Value.Type, VariableScope.Global, () => LmValue.Default(saved.Value.Type));
            variable.CopyFrom(saved.Value);
        }
    }

    internal void RestoreValueStack(IEnumerable<IReadOnlyList<PushedVariable>> groups)
    {
        valueStack.Clear();
        valueStack.AddRange(groups.Select(g => (IReadOnlyList<PushedVariable>)g.Select(v => new PushedVariable(v.Name, v.Value.Clone())).ToArray()));
    }
}
