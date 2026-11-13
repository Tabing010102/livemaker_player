using System.Globalization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Lsc;

public sealed class LscComparisonTests(ITestOutputHelper output)
{
    [Fact]
    public void CompareEverySharedNovelSystemScriptWithCompiledSample()
    {
        var official = Path.Combine(TestResources.OfficialDirectory, "adv-type1", "ADV-TYPE1");
        var sample = TestResources.SampleExtractDirectory;
        var project = LprProject.Read(File.ReadAllBytes(Path.Combine(official, "live.lpr")));
        var binaries = Directory.EnumerateFiles(sample, "*.lsb", SearchOption.AllDirectories).ToDictionary(p => GamePath.Normalize(Path.GetRelativePath(sample, p)),
            p => LsbScript.Read(File.ReadAllBytes(p), LmEncoding.Cp932), StringComparer.OrdinalIgnoreCase);
        var sources = Directory.EnumerateFiles(Path.Combine(official, "ノベルシステム"), "*.lsc", SearchOption.AllDirectories).ToDictionary(p => GamePath.ParseReference(Path.GetRelativePath(official, p)).Path,
            p => LscReader.Read(File.ReadAllBytes(p), project: project), StringComparer.OrdinalIgnoreCase);
        var total = 0; var binaryTotal = 0; var aligned = 0; var equal = 0; var files = 0; var sameSequence = 0; var exactFiles = 0;
        var fieldCount = 0; var fieldEqual = 0; var categories = new Dictionary<string, int>(StringComparer.Ordinal);
        var parameterCount = 0; var parameterEqual = 0;
        var examples = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, source) in sources.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!binaries.TryGetValue(name, out var binary)) { output.WriteLine($"MISSING {name}"); continue; }
            files++; total += source.Commands.Count; binaryTotal += binary.Commands.Count;
            var pairs = Align(source.Commands, binary.Commands).ToArray(); aligned += pairs.Length;
            foreach (var extra in source.Commands.Except(pairs.Select(p => p.Source)))
                output.WriteLine($"EXTRA {name} #{extra.LineNumber} {extra.Type} {string.Join(" | ", Fields(extra, name, sources).Where(p => p.Key is not ("Indent" or "NotUpdate" or "Mute")).Select(p => p.Key + "=" + p.Value))}");
            var matches = 0;
            foreach (var (a, b) in pairs)
            {
                var left = Fields(a, name, sources); var right = Fields(b, name, binaries); var same = true;
                foreach (var key in left.Keys.Union(right.Keys).Order(StringComparer.Ordinal))
                {
                    fieldCount++;
                    var parameter = key is not ("Indent" or "NotUpdate" or "Mute");
                    if (parameter) parameterCount++;
                    if (left.GetValueOrDefault(key, "empty") == right.GetValueOrDefault(key, "empty")) { fieldEqual++; if (parameter) parameterEqual++; continue; }
                    same = false; var category = a.Type + "." + key; categories[category] = categories.GetValueOrDefault(category) + 1;
                    examples.TryAdd(category, $"{name} source#{a.LineNumber}/binary#{b.LineNumber}: {left.GetValueOrDefault(key)} <> {right.GetValueOrDefault(key)}");
                }
                if (same) matches++;
            }
            var sequence = source.Commands.Select(c => c.Type).SequenceEqual(binary.Commands.Select(c => c.Type));
            if (sequence) sameSequence++; if (sequence && matches == source.Commands.Count) exactFiles++;
            equal += matches;
            output.WriteLine($"ROW {name} | {source.Commands.Count} | {binary.Commands.Count} | {pairs.Length} | {matches} | {(sequence ? "same" : "changed")}");
        }
        output.WriteLine($"TOTAL files={files}, sequence={sameSequence}, exactFiles={exactFiles}, source={total}, binary={binaryTotal}, aligned={aligned}, equal={equal}, fields={fieldEqual}/{fieldCount}, parameters={parameterEqual}/{parameterCount}");
        foreach (var (key, count) in categories.OrderByDescending(p => p.Value)) output.WriteLine($"DIFF {key} {count}: {examples[key]}");
        Assert.Equal(86, files); Assert.True(sameSequence >= 65); Assert.True(equal > 3800);
    }

    private static IEnumerable<(LsbCommand Source, LsbCommand Binary)> Align(IReadOnlyList<LsbCommand> a, IReadOnlyList<LsbCommand> b)
    {
        static bool Matches(LsbCommand left, LsbCommand right) => left.Type == right.Type &&
            (left.Type is not (CommandType.VarNew or CommandType.VarDel or CommandType.Label) || left.Get<LsbString>("Name").Text == right.Get<LsbString>("Name").Text);
        var lengths = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
            for (var j = b.Count - 1; j >= 0; j--)
                lengths[i, j] = Matches(a[i], b[j]) ? lengths[i + 1, j + 1] + 1 : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
        var x = 0; var y = 0;
        while (x < a.Count && y < b.Count)
        {
            if (Matches(a[x], b[y])) { yield return (a[x++], b[y++]); }
            else if (lengths[x + 1, y] >= lengths[x, y + 1]) x++; else y++;
        }
    }

    private static Dictionary<string, string> Fields(LsbCommand command, string path, IReadOnlyDictionary<string, LsbScript> scripts)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal)
        { ["Indent"] = command.Indent.ToString(CultureInfo.InvariantCulture), ["NotUpdate"] = command.NotUpdate.ToString(CultureInfo.InvariantCulture), ["Mute"] = command.Mute.ToString(CultureInfo.InvariantCulture) };
        foreach (var (key, value) in command.Arguments)
        {
            if (command.Type == CommandType.GameSave && key == "Label") continue;
            if (command.Type == CommandType.GameSave && key == "Page")
            { result[key] = Reference(new((LsbString)value, command.Get<uint>("Label")), path, scripts); continue; }
            result[key] = value switch
            {
                LiveParser expression => Expression(expression),
                LsbString text => text.Text,
                LabelReference reference => Reference(reference, path, scripts),
                List<LiveParser> expressions => string.Join(";", expressions.Select(Expression)),
                uint index when key is "Start" or "End" => index == uint.MaxValue || index == scripts[path].Commands.Count ? "EOF"
                    : index < scripts[path].Commands.Count ? scripts[path].Commands[(int)index].Type.ToString() : "INVALID",
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
            };
        }
        foreach (var parameter in command.Components)
            if (parameter.Expression.Operations.Count != 0) result[parameter.Property.ToString()] = Expression(parameter.Expression);
        return result;
    }

    private static string Reference(LabelReference reference, string current, IReadOnlyDictionary<string, LsbScript> scripts)
    {
        var parsed = GamePath.ParseReference(reference.Page.Text); var path = parsed.Path.Length == 0 ? current : parsed.Path;
        var label = parsed.Label;
        if (label is null && scripts.TryGetValue(path, out var target) && reference.Label < target.Commands.Count)
        {
            var command = target.Commands[(int)reference.Label];
            label = command.Type == CommandType.Label ? command.Get<LsbString>("Name").Text : reference.Label == 0 ? null : command.Type.ToString();
        }
        return path.ToUpperInvariant() + ":" + label;
    }

    private sealed record Node(string Text, Operand? Literal = null);
    private static string Expression(LiveParser parser)
    {
        if (parser.Operations.Count == 0) return "empty";
        var values = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
        var assignments = new List<string>(); var last = new Node("");
        Node OperandNode(Operand operand) => operand is Operand.Variable variable
            ? values.GetValueOrDefault(variable.Name.Text) ?? new("var:" + variable.Name.Text)
            : new(operand is Operand.Boolean boolean ? (boolean.Value ? "1" : "0") : operand.Render(), operand);
        foreach (var operation in parser.Operations)
        {
            var args = operation.Operands.Select(OperandNode).ToArray();
            if (operation.Operator is OperatorType.None or OperatorType.Assign) last = args.FirstOrDefault() ?? new("0", new Operand.Integer(0));
            else if (operation.Operator is not (OperatorType.Function or OperatorType.ArrayAccess) && args.All(a => a.Literal is not null))
            {
                try { last = OperandNode(LscExpressionCompiler.ToOperand(ExpressionEvaluator.Calculate(operation.Operator, args.Select(a => LmValue.FromOperand(a.Literal!)).ToArray()))); }
                catch (ArithmeticException) { last = new(operation.Operator + "(" + string.Join(",", args.Select(a => a.Text)) + ")"); }
            }
            else last = new((operation.Function?.ToString() ?? operation.Operator.ToString()) + "(" + string.Join(",", args.Select(a => a.Text)) + ")");
            var destination = operation.Result.Text;
            if (destination.StartsWith("____", StringComparison.Ordinal)) values[destination] = last;
            else assignments.Add(destination + "=" + last.Text);
        }
        return assignments.Count > 0 ? string.Join(";", assignments) : last.Text;
    }
}
