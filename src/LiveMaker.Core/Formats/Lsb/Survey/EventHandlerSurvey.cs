using System.Xml;
using System.Xml.Linq;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Formats.Lsb.Survey;

/// <summary>Recognizes comparisons against @ParamStr[0], without interpreting event handlers.</summary>
public static class EventHandlerSurvey
{
    public static List<string> ReadCompiled(LsbScript script)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var expression in script.Commands.SelectMany(c => c.Expressions()))
        {
            var parameterVariables = new HashSet<string>(StringComparer.Ordinal);
            var literals = new LiteralAssignments();
            foreach (var operation in expression.Operations)
            {
                if (operation.Operator == OperatorType.ArrayAccess && operation.Operands is
                    [Operand.Variable { Name.Text: "@ParamStr" }, Operand.Integer { Value: 0 }])
                    parameterVariables.Add(operation.Result.Text);
                if (operation.Operator == OperatorType.Equal && operation.Operands.Count == 2)
                    for (var i = 0; i < 2; i++)
                        if (operation.Operands[i] is Operand.Variable variable && parameterVariables.Contains(variable.Name.Text)
                            && literals.Resolve(operation.Operands[1 - i]) is Operand.String name) names.Add(name.Value.Text);
                literals.Observe(operation);
            }
        }
        return names.Order(StringComparer.Ordinal).ToList();
    }

    public static Dictionary<string, List<string>> ReadOfficial(ISurveyFileSource source)
    {
        _ = LmEncoding.Cp932;
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var file in source.Files.Where(f => f.Name.Replace('\\', '/').EndsWith("/イベント.lsc", StringComparison.Ordinal)))
        {
            using var input = source.OpenRead(file.Name);
            using var stream = new MemoryStream();
            input.CopyTo(stream);
            if (stream.GetBuffer().AsSpan(0, (int)stream.Length).StartsWith("LiveMaker"u8)) continue;
            stream.Position = 0;
            // Official LSC uses numeric references to control characters such as &#2;.
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = false });
            var document = XDocument.Load(reader);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in document.Descendants("Calc"))
            {
                if (!element.Value.Contains("@ParamStr[0]", StringComparison.Ordinal)) continue;
                var tokens = ExpressionLexer.Tokenize(element.Value);
                if (tokens is [{ Kind: ExpressionTokenKind.SystemVariable, Value: "@ParamStr" },
                    { Kind: ExpressionTokenKind.LeftBracket }, { Kind: ExpressionTokenKind.Number, Value: "0" },
                    { Kind: ExpressionTokenKind.RightBracket }, { Kind: ExpressionTokenKind.Operator, Value: "==" },
                    { Kind: ExpressionTokenKind.String } name, { Kind: ExpressionTokenKind.End }]) names.Add(name.Value);
            }
            if (names.Count != 0) result.Add(file.Name, names.Order(StringComparer.Ordinal).ToList());
        }
        return result;
    }
}
