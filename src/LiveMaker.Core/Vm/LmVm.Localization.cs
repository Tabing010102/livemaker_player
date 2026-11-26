using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    /// <summary>Rebinds active frames and text without executing instructions, expressions or notifications again.</summary>
    public void RefreshLocalization(IReadOnlyDictionary<string, LsbScript>? previousScripts = null, IReadOnlyDictionary<string, string>? names = null)
    {
        var menuParameters = new Dictionary<(Frame, int), string>();
        foreach (var frame in frames)
        {
            var replacement = scripts.Load(frame.Path);
            if (!frame.Script.Commands.Select(c => (c.Type, c.LineNumber)).SequenceEqual(replacement.Commands.Select(c => (c.Type, c.LineNumber))))
                throw new InvalidDataException($"Live translation changed the command structure of {frame.Path}; restart to load this script override.");
            frame.Script = replacement;
        }
        foreach (var owner in Scene.Objects)
        {
            if (owner.TextPlayback is { Finished: false, DisplayOnly: false } playback)
            {
                var script = scripts.Load(playback.Origin.Script);
                if ((uint)playback.Origin.Instruction < script.Commands.Count && script.Commands[playback.Origin.Instruction].Text is { } word)
                    playback.Relocalize(this, owner, word, names);
            }
            else if (owner.Origin is { } origin && previousScripts?.TryGetValue(origin.Script, out var old) == true
                && (uint)origin.Instruction < old.Commands.Count)
            {
                var current = scripts.Load(origin.Script);
                if ((uint)origin.Instruction >= current.Commands.Count) continue;
                var original = TextProperty(old.Commands[origin.Instruction]);
                var translated = TextProperty(current.Commands[origin.Instruction]);
                if (original is null || translated is null) continue;
                var before = (LiteralAssignments.Result(original) as Operand.String)?.Value.Text;
                var after = (LiteralAssignments.Result(translated) as Operand.String)?.Value.Text;
                if (owner.Kind == SceneObjectKind.Menu && ParameterIndex(original) is int index && ParameterIndex(translated) == index)
                {
                    before = owner.Get(PropertyType.PR_TEXT).AsString();
                    int depth = frames.FindLastIndex(f => !f.IsEvent && f.Script == current &&
                        (uint)index < f.Parameters.Count && f.Parameters.Get(index).AsString() == before);
                    if (depth > 0)
                    {
                        var caller = frames[depth - 1];
                        if (previousScripts.TryGetValue(caller.Path, out var previous))
                            after = TranslateMenuArgument(previous, caller.Script, caller.Pc - 1, index, before);
                        if (after != null) menuParameters[(frames[depth], index)] = after;
                    }
                }
                if (before is not null && after is not null && owner.Get(PropertyType.PR_TEXT).AsString() == before && before != after)
                {
                    var labels = EventGlyph.SplitParameters(after);
                    if (owner.Kind == SceneObjectKind.Menu && labels.Count == owner.MenuItems.Count)
                    {
                        owner.Set(PropertyType.PR_TEXT, after);
                        for (int i = 0; i < labels.Count; i++) owner.MenuItems[i].Name = labels[i];
                        continue;
                    }
                    var flags = owner.MenuItems.Select(m => (m.Enabled, m.Visible, m.Selected, m.Checked)).ToArray();
                    int activeIndex = owner.Control.ActiveIndex;
                    SetProperty(owner.Name, PropertyType.PR_TEXT, after);
                    for (int i = 0; i < flags.Length && i < owner.MenuItems.Count; i++)
                    {
                        var item = owner.MenuItems[i]; (item.Enabled, item.Visible, item.Selected, item.Checked) = flags[i];
                    }
                    owner.Control.ActiveIndex = activeIndex >= 0 && activeIndex < owner.MenuItems.Count ? activeIndex : -1;
                }
            }
        }
        foreach (var ((frame, index), after) in menuParameters) frame.Parameters.Set(after, index);
    }

    private static LiveParser? TextProperty(LsbCommand command) =>
        command.Components.FirstOrDefault(c => c.Property == PropertyType.PR_TEXT)?.Expression;

    // Follow only the compiler's direct copies. Evaluating the original expression again could fire game code.
    private static ParserOperation? ReturnedOperation(LiveParser expression)
    {
        var ops = expression.Operations;
        if (ops.Count == 0) return null;
        var op = ops[^1];
        for (int i = ops.Count - 2; i >= 0 && op is { Operator: OperatorType.Assign, Operands: [Operand.Variable v] }; i--)
            if (ops[i].Result.Text == v.Name.Text) op = ops[i];
        return op;
    }

    private static int? ParameterIndex(LiveParser expression) => ReturnedOperation(expression) is
        { Operator: OperatorType.ArrayAccess, Operands: [Operand.Variable { Name.Text: "@ParamStr" }, Operand.Integer i] } ? i.Value : null;

    private static string? JoinedArray(LiveParser expression) => ReturnedOperation(expression) is
        { Function: CalcFunction.ArrayToString, Operands: [Operand.Variable v] } ? v.Name.Text : null;

    private static string? TranslateMenuArgument(LsbScript old, LsbScript current, int call, int index, string value)
    {
        // A choice block declares an array, appends its labels, and passes ArrayToString to the menu script.
        // Resolve changed literal arguments by instruction. Conflicting translations keep their original label.
        if ((uint)call >= old.Commands.Count || old.Commands[call].Type != CommandType.Call) return null;
        var args = old.Commands[call].Get<List<LiveParser>>("Params");
        var updated = current.Commands[call].Get<List<LiveParser>>("Params");
        if ((uint)index >= args.Count || (uint)index >= updated.Count || JoinedArray(args[index]) is not { } array ||
            JoinedArray(updated[index]) != array) return null;
        var labels = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int pc = call - 1; pc >= 0; pc--)
        {
            var a = old.Commands[pc];
            if (a.Type is CommandType.VarNew or CommandType.VarDel && a.Get<LsbString>("Name").Text == array) break;
            if (a.Type != CommandType.Calc) continue;
            if (ArrayLabel(a, array) is { } before && ArrayLabel(current.Commands[pc], array) is { } after)
                labels[before] = labels.TryGetValue(before, out var previous) && previous != after ? null : after;
        }
        var items = value.Split("\r\n", StringSplitOptions.None);
        bool changed = false;
        for (int i = 0; i < items.Length; i++)
            if (labels.GetValueOrDefault(items[i]) is { } text && text != items[i]) { items[i] = text; changed = true; }
        return changed ? string.Join("\r\n", items) : null;
    }

    private static string? ArrayLabel(LsbCommand command, string array)
    {
        var literals = new LiteralAssignments();
        foreach (var op in command.Get<LiveParser>("Calc").Operations)
        {
            if (op.Function is CalcFunction.AddArray or CalcFunction.InsertArray && op.Operands[0] is Operand.Variable v
                && v.Name.Text == array && literals.Resolve(op.Operands[^1]) is Operand.String s) return s.Value.Text;
            literals.Observe(op);
        }
        return null;
    }

    public void ReflowLocalizedText()
    {
        viewHeights.Clear();
        foreach (var owner in Scene.Objects)
            if (owner.TextPlayback is { Finished: false, DisplayOnly: false } playback) playback.Relocalize(this, owner, playback.Text);
    }

    /// <summary>Hands device input to a host overlay without synthesizing map-out or key-up callbacks.</summary>
    public void SuspendInput()
    {
        Input.Reset();
        foreach (var owner in Scene.Objects) owner.Control.Hovered = false;
        SetEditComposition("", 0);
    }
}
