using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.Vm;

namespace LiveMaker.Tests.Expressions;

public sealed class EvaluationTests
{
    [Fact]
    public void AllOperandReferencesResolveBeforeAnyScalarReadAndADestinationWriteIsLast()
    {
        var runtime = new ExpressionRuntime(); var events = new List<string>();
        bool failExtra = false;
        runtime.SystemResolver = name =>
        {
            events.Add("resolve:" + name);
            return new(() =>
            {
                events.Add("read:" + name);
                if (name == "@extra" && failExtra) throw new InvalidOperationException("extra");
                return 1;
            }, value => events.Add($"write:{name}={value}"));
        };
        var parser = new LiveParser();
        var op = new ParserOperation { Operator = OperatorType.Plus, Result = ExecutionTests.Str("@dest") };
        foreach (string name in new[] { "@a", "@b", "@extra" }) op.Operands.Add(new Operand.Variable(ExecutionTests.Str(name)));
        parser.Operations.Add(op);
        string[] reads = ["resolve:@a", "resolve:@b", "resolve:@extra", "resolve:@dest", "read:@a", "read:@b", "read:@extra"];
        runtime.Evaluator.Evaluate(parser);
        Assert.Equal([.. reads, "read:@dest", "write:@dest=2", "read:@dest"], events);
        events.Clear(); failExtra = true;
        Assert.Throws<InvalidOperationException>(() => runtime.Evaluator.Evaluate(parser)); Assert.Equal(reads, events);
    }

    [Fact]
    public void NestedHostCallsKeepTheirOwnArgumentsAndWritableArrayReferences()
    {
        var runtime = new ExpressionRuntime();
        var array = runtime.Variables.Declare("a", OperandType.Integer, VariableScope.Global, () => 0);
        array.Resize(2); var held = array.Hold([1], 31);
        List<IReadOnlyList<FunctionArgument>> captured = [];
        runtime.HostFunction = (_, args) =>
        {
            captured.Add(args);
            if (captured.Count == 1) runtime.Evaluator.Evaluate("GetProp(a[0], 7)");
            args[0].Set(args[1].Value); return 0;
        };
        runtime.Evaluator.Evaluate("GetProp(a[1], 17)");
        Assert.Equal(7, array.Get(0).AsInt()); Assert.Equal(31, array.Get(1).AsInt()); Assert.Equal(1, held.BlockedWrites);
        array.Release(held); captured[0][0].Set(captured[0][1].Value);
        Assert.Equal(17, array.Get(1).AsInt()); Assert.Equal(7, captured[1][0].Value.AsInt());
        runtime.HostFunction = (_, _) => runtime.Evaluator.Evaluate("GetProp(1, 2)");
        Assert.Throws<ExpressionEvaluationException>(() => runtime.Evaluator.Evaluate("GetProp(1, 2)"));
        Assert.Equal(24, runtime.Evaluator.Evaluate("a[0] + a[1]").AsInt());
    }

    [Fact]
    public void NumericPageExpressionIsEvaluatedBeforeAssigningTheStringCaption()
    {
        var runtime = new ExpressionRuntime();
        runtime.Variables.Declare("s", OperandType.String, VariableScope.Global, () => "");
        runtime.Variables.Declare("page", OperandType.Integer, VariableScope.Global, () => 0);
        runtime.Variables.Declare("count", OperandType.Integer, VariableScope.Global, () => 12);
        // This is the three-address sequence in the sample's CG thumbnail script, line 33.
        var native = new LiveParser();
        var divide = new ParserOperation { Operator = OperatorType.Divide, Result = ExecutionTests.Str("____0") };
        divide.Operands.AddRange([new Operand.Variable(ExecutionTests.Str("page")), new Operand.Variable(ExecutionTests.Str("count"))]);
        var plus = new ParserOperation { Operator = OperatorType.Plus, Result = ExecutionTests.Str("____1") };
        plus.Operands.AddRange([new Operand.Integer(1), new Operand.Variable(ExecutionTests.Str("____0"))]);
        var assign = new ParserOperation { Operator = OperatorType.Assign, Result = ExecutionTests.Str("s") };
        assign.Operands.Add(new Operand.Variable(ExecutionTests.Str("____1"))); native.Operations.AddRange([divide, plus, assign]);
        Assert.Equal("1", runtime.Evaluator.Evaluate(native).AsString());
        Assert.Equal("1", runtime.Evaluator.Evaluate("s = 1 + page / count").AsString());
        runtime.Evaluator.Evaluate("page = 12");
        Assert.Equal("2", runtime.Evaluator.Evaluate("s = 1 + page / count").AsString());
        Assert.Equal("1.5", runtime.Evaluator.Evaluate("s = 3 / 2.0").AsString());
    }

    [Theory]
    [InlineData("2 + 3 * 4", "14")]
    [InlineData("(2 + 3) * 4", "20")]
    [InlineData("-7 / 2", "-3")]
    [InlineData("-7 % 2", "-1")]
    [InlineData("7 / 2.0", "3.5")]
    [InlineData("$FF & 3", "3")]
    [InlineData("1 << 3", "8")]
    [InlineData("\"2\" > \"10\"", "TRUE")]
    [InlineData("2 > \"10\"", "FALSE")]
    [InlineData("\"02\" == 2", "FALSE")]
    [InlineData("2 == \"02\"", "TRUE")]
    [InlineData("3 <> 4", "TRUE")]
    [InlineData("Not(FALSE) & TRUE", "1")]
    [InlineData("\"ソ表\\n\\301\"", "ソ表\r\n\\301")]
    [InlineData("\"100\" ++ 50", "10050")]
    public void TextAndSerializedCompiledFormsAgree(string source, string expected)
    {
        var runtime = new ExpressionRuntime();
        var expression = ExpressionParser.Parse(source);
        var script = new LsbScript();
        var command = new LsbCommand { Type = CommandType.Calc }; command.Arguments["Calc"] = expression;
        script.Commands.Add(command);
        var compiled = LsbScript.Read(script.Write(), System.Text.Encoding.UTF8).Commands[0].Get<LiveParser>("Calc");
        Assert.Equal(expected, runtime.Evaluator.Evaluate(source).AsString());
        Assert.Equal(runtime.Evaluator.Evaluate(source), runtime.Evaluator.Evaluate(compiled));
    }
    [Fact]
    public void DestinationTypeAndArrayElementReferencesSurviveThreeAddressEvaluation()
    {
        var runtime = new ExpressionRuntime();
        runtime.Variables.Declare("n", OperandType.Integer, VariableScope.Global, () => 50);
        runtime.Variables.Declare("s", OperandType.String, VariableScope.Global, () => "100");
        Assert.Equal(150, runtime.Evaluator.Evaluate("n = n + s").AsInt());
        Assert.Equal("100150", runtime.Evaluator.Evaluate("s = s ++ n").AsString());
        runtime.Evaluator.Evaluate("SetArray(n, 2, 3)");
        runtime.Evaluator.Evaluate("n[1,2] = 7");
        runtime.Evaluator.Evaluate("n[0,0] = n[1,2] + 3");
        Assert.Equal(10, runtime.Evaluator.Evaluate("n").AsInt());
        Assert.Equal(7, runtime.Evaluator.Evaluate("n[1,2]").AsInt());
        Assert.Equal(6, runtime.Evaluator.Evaluate("GetArraySize(n)").AsInt());
    }
    [Fact]
    public void ByteFunctionsAndMutationUseLogicalLegacyBytes()
    {
        var runtime = new ExpressionRuntime();
        runtime.Variables.Declare("s", OperandType.String, VariableScope.Global, () => "あいうえお");
        Assert.Equal(10, runtime.Evaluator.Evaluate("Length(s)").AsInt());
        Assert.Equal(5, runtime.Evaluator.Evaluate("Pos(\"うえ\",s)").AsInt());
        Assert.Equal(3, runtime.Evaluator.Evaluate("JPos(\"うえ\",s)").AsInt());
        Assert.Equal("あ", runtime.Evaluator.Evaluate("FixStr(Copy(s,1,3))").AsString());
        runtime.Evaluator.Evaluate("Delete(s,3,2)");
        Assert.Equal("あうえお", runtime.Evaluator.Evaluate("s").AsString());
        runtime.Evaluator.Evaluate("JInsert(\"𠀀汉\",s,2)");
        Assert.Equal("あ𠀀汉うえお", runtime.Evaluator.Evaluate("s").AsString());
        Assert.Equal(12, runtime.Evaluator.Evaluate("Length(s)").AsInt());
    }
    [Fact]
    public void OrdPreservesNativeBytesAndHandlesBothByteSlicePlaceholders()
    {
        var runtime = new ExpressionRuntime();
        var s = runtime.Variables.Declare("s", OperandType.String, VariableScope.Global,
            () => NativeStringBytes.Decode([0x82], LmEncoding.Cp932));
        Assert.Equal(0x82, runtime.Evaluator.Evaluate("Ord(s)").AsInt());
        s.Set(NativeStringBytes.Remember("≒", LmEncoding.Cp932, [0x87, 0x90]));
        Assert.Equal(0x87, runtime.Evaluator.Evaluate("Ord(s)").AsInt());
        Assert.Equal(0xef, runtime.Evaluator.Evaluate("Ord(Copy(\"あ\", 1, 1))").AsInt());
        Assert.Equal(0xef, runtime.Evaluator.Evaluate("Ord(Copy(\"あ\", 2, 1))").AsInt());
    }
    [Theory]
    [InlineData("", 0)]
    [InlineData("A", 65)]
    [InlineData("\u0001", 1)]
    [InlineData("ノ", 0x83)]
    [InlineData("亜", 0x88)]
    [InlineData("村", 0x91)]
    [InlineData("ノ诺", 0x83)]
    [InlineData("诺", 0xe8)]
    [InlineData("圣", 0xe5)]
    [InlineData("😀", 0xf0)]
    public void OrdFallsBackToUtf8OnlyWhenTheFirstCharacterIsUnencodable(string text, int expected)
    {
        var runtime = new ExpressionRuntime();
        runtime.Variables.Declare("s", OperandType.String, VariableScope.Global, () => text);
        Assert.Equal(expected, runtime.Evaluator.Evaluate("Ord(s)").AsInt());
    }
    [Theory]
    [InlineData("ノズ村", "ノズ")]
    [InlineData("聖都パラント", "パラント")]
    [InlineData("诺斯村", "")]
    [InlineData("圣都帕兰德", "")]
    public void PlaceNameLoopCompletesWithOriginalAndTranslatedText(string place, string expected)
    {
        // 000013BF.lsb:346–350 scans the place name backwards, deleting characters by lead byte.
        var condition = ExecutionTests.Command(CommandType.If, ("Calc", ExpressionParser.Parse("Ord(JCopy(s, i, 1)) >= 136")));
        condition.Indent = 1;
        var delete = ExecutionTests.Calc("JDelete(s, i, 1)"); delete.Indent = 2;
        var source = new MemoryScriptSource();
        source.Add("main.lsb", ExecutionTests.Script(
            ExecutionTests.Calc("s = place"),
            ExecutionTests.Command(CommandType.WhileInit, ("Calc", ExpressionParser.Parse("i = JLength(s)"))),
            ExecutionTests.Command(CommandType.While, ("Calc", ExpressionParser.Parse("i >= 1")), ("End", uint.MaxValue)),
            condition, delete,
            ExecutionTests.Command(CommandType.WhileLoop, ("Calc", ExpressionParser.Parse("i = i - 1")), ("Start", 2u))));
        using var vm = new LmVm(source);
        vm.Expressions.Variables.Declare("place", OperandType.String, VariableScope.Global, () => place);
        vm.Expressions.Variables.Declare("s", OperandType.String, VariableScope.Global, () => "");
        vm.Expressions.Variables.Declare("i", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Start("main.lsb"); vm.Update(0);
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.Equal(VmState.Completed, vm.State);
        Assert.Equal(expected, vm.Expressions.Evaluator.Evaluate("s").AsString());
    }
    [Fact]
    public void ArrayBuiltinsMutateDestinationAndPreserveEmptyRows()
    {
        var runtime = new ExpressionRuntime();
        runtime.Variables.Declare("a", OperandType.String, VariableScope.Global, () => "");
        runtime.Variables.Declare("b", OperandType.String, VariableScope.Global, () => "");
        runtime.Evaluator.Evaluate("StringToArray(\"x\\n\\ny\\n\", a)");
        Assert.Equal(3, runtime.Evaluator.Evaluate("GetArraySize(a)").AsInt());
        runtime.Evaluator.Evaluate("CopyArray(b,a)");
        runtime.Evaluator.Evaluate("TrimArray(a)");
        Assert.Equal("x|y", runtime.Evaluator.Evaluate("ArrayToString(a,\"|\")").AsString());
        Assert.Equal(3, runtime.Evaluator.Evaluate("GetArraySize(b)").AsInt());
        Assert.Equal(1, runtime.Evaluator.Evaluate("IndexOfStr(a,\"Y\",FALSE)").AsInt());
        Assert.Equal("XBCXbc", runtime.Evaluator.Evaluate("StringReplace(\"ABCabc\",\"A\",\"X\",TRUE,TRUE)").AsString());
    }
    [Fact]
    public void StringToArrayEmptyInputKeepsOneEmptyDefaultDelimitedElement()
    {
        var runtime = new ExpressionRuntime();
        runtime.Variables.Declare("a", OperandType.String, VariableScope.Global, () => "seed");
        runtime.Variables.Declare("b", OperandType.String, VariableScope.Global, () => "seed");

        runtime.Evaluator.Evaluate("StringToArray(\"\", a)");
        Assert.Equal(1, runtime.Evaluator.Evaluate("GetArraySize(a)").AsInt());
        Assert.Equal("", runtime.Evaluator.Evaluate("a[0]").AsString());

        runtime.Evaluator.Evaluate("StringToArray(\"\", b, \",\")");
        Assert.Equal(0, runtime.Evaluator.Evaluate("GetArraySize(b)").AsInt());

        // The EventGlyph splitter is a separate contract and remains zero-row
        // for empty text.
        Assert.Empty(EventGlyph.SplitParameters(""));
        Assert.Equal(["x", "", "y"], FunctionLibrary.Split("x\n\ny\n", null));
        Assert.Equal(["abc"], FunctionLibrary.Split("abc", ""));
    }
    [Fact]
    public void UnknownImplementedTableFunctionReportsAndReturnsDefault()
    {
        var runtime = new ExpressionRuntime(); var unknown = new List<string>();
        runtime.ReportUnimplemented = (kind, name) => unknown.Add(kind + ":" + name);
        Assert.Equal(0, runtime.Invoke((CalcFunction)255, []).AsInt());
        Assert.Equal(["func:255"], unknown);
        Assert.Throws<ExpressionEvaluationException>(() => runtime.Evaluator.Evaluate("unknown + 1"));
    }
    [Fact]
    public void ChrByteAssemblyProducesCp932TextBeforeCalcLexing()
    {
        var runtime = new ExpressionRuntime(); runtime.Variables.Declare("s", OperandType.String, VariableScope.Global, () => "");
        runtime.Evaluator.Evaluate("s = Chr(149)"); runtime.Evaluator.Evaluate("s = s ++ Chr(92)");
        Assert.Equal(149, runtime.Evaluator.Evaluate("Ord(Chr(149))").AsInt());
        Assert.Equal("表", runtime.Evaluator.Evaluate("s").AsString());
        runtime.Evaluator.Evaluate("s = Chr(131) ++ Chr(92)"); Assert.Equal("ソ", runtime.Evaluator.Evaluate("s").AsString());
        Assert.False(LmValue.From("1.5").AsBool()); Assert.False(LmValue.From("true").AsBool());
        Assert.True(LmValue.From("TRUE").AsBool()); Assert.Equal(-3, LmValue.From(-3.99).AsInt());
    }
    [Fact]
    public void IndependentCompiledOperationsUseLeftTypedComparisonAndLiteralStrings()
    {
        var runtime = new ExpressionRuntime();
        var parser = new LiveParser();
        var compare = new ParserOperation { Operator = OperatorType.Equal, Result = ExecutionName("____0") };
        compare.Operands.Add(new Operand.Integer(2)); compare.Operands.Add(new Operand.String(ExecutionName("02"))); parser.Operations.Add(compare);
        Assert.Equal(runtime.Evaluator.Evaluate("2 == \"02\""), runtime.Evaluator.Evaluate(parser));
        var literal = new LiveParser();
        var assign = new ParserOperation { Operator = OperatorType.Assign, Result = ExecutionName("____arg") };
        assign.Operands.Add(new Operand.String(ExecutionName("\\n\\301"))); literal.Operations.Add(assign);
        Assert.Equal("\\n\\301", runtime.Evaluator.Evaluate(literal).AsString());
        static LsbString ExecutionName(string text) => LsbString.FromText(text, System.Text.Encoding.UTF8);
    }
}
