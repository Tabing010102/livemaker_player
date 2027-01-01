using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Expressions;

public sealed class EvaluationFrameTests
{
    private static Operand.Variable Var(string name) => new(Str(name));
    private static ParserOperation Op(OperatorType op, string result, params Operand[] operands)
    {
        var operation = new ParserOperation { Operator = op, Result = Str(result) };
        operation.Operands.AddRange(operands);
        return operation;
    }
    private static LiveParser Program(params ParserOperation[] operations)
    {
        var parser = new LiveParser(); parser.Operations.AddRange(operations); return parser;
    }

    [Fact]
    public void TemporaryDestinationsKeepTheirTypeAndDeclaredNamesTakePrecedence()
    {
        var runtime = new ExpressionRuntime();
        var declared = runtime.Variables.Declare("____global", OperandType.Integer, VariableScope.Global, () => 5);
        var parser = Program(
            Op(OperatorType.Assign, "", new Operand.String(Str(""))),
            Op(OperatorType.Plus, "", new Operand.Integer(2), new Operand.Integer(3)),
            Op(OperatorType.Assign, "____GLOBAL", Var("")),
            Op(OperatorType.None, "____A"),
            Op(OperatorType.Assign, "____a", new Operand.Float(Extended80.FromDouble(2.9))),
            Op(OperatorType.Plus, "____arg", Var("____A"), Var("____global")));
        Assert.Equal(LmValue.From(25), runtime.Evaluator.Evaluate(parser));
        Assert.Equal(23, declared.Get().AsInt());
        Assert.Equal("Assignment to unknown variable '___x'.", Assert.Throws<ExpressionEvaluationException>(
            () => runtime.Evaluator.Evaluate("___x = 1")).Message);
    }

    [Fact]
    public void OverflowSlotsRetainAliasesAndClearOnException()
    {
        var runtime = new ExpressionRuntime();
        var parser = new LiveParser();
        for (int i = 0; i < 20; i++) parser.Operations.Add(Op(OperatorType.Assign, $"____v{i}", new Operand.Integer(i)));
        parser.Operations.Add(Op(OperatorType.ArrayAccess, "____V19", Var("____V1"), new Operand.Integer(0)));
        parser.Operations.Add(Op(OperatorType.Assign, "____v19", new Operand.Integer(7)));
        parser.Operations.Add(Op(OperatorType.Plus, "____arg", Var("____v1"), Var("____V18")));
        Assert.Equal(25, runtime.Evaluator.Evaluate(parser).AsInt());
        parser.Operations.Add(Op(OperatorType.Divide, "____arg", new Operand.Integer(1), new Operand.Integer(0)));
        Assert.Throws<DivideByZeroException>(() => runtime.Evaluator.Evaluate(parser));
        Assert.Equal("Unknown variable '____v19'.", Assert.Throws<ExpressionEvaluationException>(
            () => runtime.Evaluator.Evaluate("____v19")).Message);
        Assert.Equal(3, runtime.Evaluator.Evaluate("1 + 2").AsInt());
    }

    [Fact]
    public void ArrayAssignmentReadsBackTheLockedOrConvertedValueAndKeepsTheFlatIndex()
    {
        var runtime = new ExpressionRuntime();
        var array = runtime.Variables.Declare("a", OperandType.Integer, VariableScope.Global, () => 0);
        array.Resize(2, 3);
        var held = array.Hold([1, 2], 42);
        var parser = Program(
            Op(OperatorType.ArrayAccess, "____d_0", Var("a"), new Operand.Integer(1), new Operand.Integer(2)),
            Op(OperatorType.Assign, "____D_0", new Operand.String(Str("17"))));
        Assert.Equal(LmValue.From(42), runtime.Evaluator.Evaluate(parser));
        Assert.Equal(1, held.BlockedWrites);
        array.Release(held);
        Assert.Equal(LmValue.From(17), runtime.Evaluator.Evaluate(parser));
        Assert.Equal(17, array.Get(5).AsInt());
        Assert.Equal(18, runtime.Evaluator.Evaluate("a[0,0] = a[1,2] + 1").AsInt());
        array.Resize(2);
        Assert.Equal(19, runtime.Evaluator.Evaluate("a[1] = a[0] + 1").AsInt());
        var element = ValueReference.For(array, 1);
        array.Resize(0);
        Assert.Equal("Array index 1 outside 0 elements.", Assert.Throws<ExpressionEvaluationException>(() => element.Set(7)).Message);
        ValueReference.For(array).Set(9);
        Assert.Equal(9, array.Get().AsInt());
    }

    [Fact]
    public void CustomArrayCanKeepItsIndicesEvenWithAnUnderlyingVariable()
    {
        var runtime = new ExpressionRuntime();
        List<IReadOnlyList<int>> saved = [];
        var paramStr = new ValueReference(() => "", variable: new(OperandType.String), element: indices =>
        {
            saved.Add(indices);
            return new(() => indices[0]);
        });
        runtime.SystemResolver = _ => paramStr;
        Assert.Equal(15, runtime.Evaluator.Evaluate("@ParamStr[1] * 10 + @ParamStr[5]").AsInt());
        Assert.NotSame(saved[0], saved[1]);
        Assert.Equal(1, Assert.Single(saved[0]));
        Assert.Equal("Value is read-only.", Assert.Throws<ExpressionEvaluationException>(
            () => runtime.Evaluator.Evaluate("@ParamStr[0] = 7")).Message);
        using var vm = new LmVm(new MemoryScriptSource());
        Assert.True(vm.Expressions.Evaluator.Evaluate("@FullScr = TRUE").AsBool());
        Assert.Equal("", vm.Expressions.Evaluator.Evaluate("@ParamStr[99]").AsString());
    }

    [Fact]
    public void IndexGettersRunOnceBeforeRankBoundsAndArrayChecks()
    {
        var runtime = new ExpressionRuntime();
        var array = runtime.Variables.Declare("a", OperandType.Integer, VariableScope.Global, () => 0);
        var events = new List<string>();
        runtime.SystemResolver = name =>
        {
            events.Add("resolve:" + name);
            return new(() =>
            {
                events.Add("read:" + name);
                if (name == "@fail") throw new InvalidOperationException("late");
                if (name == "@resize") array.Resize(2, 2);
                return 1;
            });
        };
        Assert.Equal("late", Assert.Throws<InvalidOperationException>(() => runtime.Evaluator.Evaluate("a[@i, @j, @fail]")).Message);
        Assert.Equal(["resolve:@i", "resolve:@j", "resolve:@fail", "read:@i", "read:@j", "read:@fail"], events);
        Assert.Equal("late", Assert.Throws<InvalidOperationException>(() => runtime.Evaluator.Evaluate("PR_LEFT[@fail]")).Message);
        Assert.Equal(7, runtime.Evaluator.Evaluate("a[@i, @resize] = 7").AsInt());
        Assert.Equal(7, array.Get(3).AsInt());
        Assert.Equal("Array rank mismatch.", Assert.Throws<ExpressionEvaluationException>(() => runtime.Evaluator.Evaluate("a[9]")).Message);
        Assert.Equal("Array index out of range.", Assert.Throws<ExpressionEvaluationException>(() => runtime.Evaluator.Evaluate("a[9,0]")).Message);
    }

    [Fact]
    public void CalcAndRetainedHostArgumentsHaveIndependentLifetimes()
    {
        var runtime = new ExpressionRuntime();
        var n = runtime.Variables.Declare("n", OperandType.Integer, VariableScope.Global, () => 0);
        runtime.Variables.Declare("loop", OperandType.String, VariableScope.Global, () => "Calc(loop)");
        var eval = runtime.Evaluator;
        Assert.Equal(6, eval.Evaluate("(2 + 3) + Calc(\"n = 4 + 5\")").AsInt());
        Assert.Equal(9, n.Get().AsInt());
        Assert.Equal("Calc recursion limit exceeded.", Assert.Throws<ExpressionEvaluationException>(() => eval.Evaluate("Calc(loop)")).Message);
        List<IReadOnlyList<FunctionArgument>> calls = [];
        runtime.HostFunction = (_, args) =>
        {
            calls.Add(args);
            Assert.Same(args[0].Reference, args[1].Reference);
            if (calls.Count == 1) eval.Evaluate("GetProp(8 + 9, ____text0)");
            args[0].Set(args[0].Value.AsInt() + 1);
            return args[1].Value;
        };
        Assert.Equal(12, eval.Evaluate("GetProp(2 + 3, ____TEXT0) + ____text0").AsInt());
        Assert.NotSame(calls[0], calls[1]);
        calls[0][0].RequireArray().Set(99);
        Assert.Equal(99, calls[0][1].Value.AsInt());
        Assert.Equal(18, calls[1][1].Value.AsInt());
    }

    [Fact]
    public void WarmConditionsArithmeticAndElementWritesAllocateNothing()
    {
        var runtime = new ExpressionRuntime(); var eval = runtime.Evaluator;
        runtime.Variables.Declare("a", OperandType.Integer, VariableScope.Global, () => 0).Resize(2);
        runtime.Variables.Declare("b", OperandType.Integer, VariableScope.Global, () => 0).Resize(2, 3);
        var condition = Program(Op(OperatorType.Equal, "____0", Var("TRUE"), Var("FALSE")),
            Op(OperatorType.Equal, "____arg", Var("____0"), Var("FALSE")));
        var increment = ExpressionParser.Parse("a[1] = a[1] + 1");
        const string copy = "b[1,2] = a[1] + PR_LEFT";
        var many = ExpressionParser.Parse("1+2+3+4+5+6+7+8+9+10+11+12");
        int Run()
        {
            if (!eval.Evaluate(condition).AsBool()) return -1;
            eval.Evaluate(increment);
            return eval.Evaluate(copy).AsInt() + eval.Evaluate(many).AsInt();
        }
        for (int i = 0; i < 100; i++) Run();
        int result = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) result = Run();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(10_100 + PropertyDefaults.ToRuntimeId(PropertyType.PR_LEFT) + 78, result);
        Assert.Equal(0, bytes);
    }
}
