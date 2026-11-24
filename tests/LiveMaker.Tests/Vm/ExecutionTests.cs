using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Tests.Vm;

public sealed class ExecutionTests
{
    [Fact]
    public void CallsRestoreParametersAndLocalShadowingWithNamedAndNumericTargets()
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(
            Variable("n", OperandType.Integer, VariableScope.Global, "1"),
            Variable("out", OperandType.String, VariableScope.Global, "\"\""),
            Call("sub.lsc:entry", "out", "\"outer\""),
            Calc("n = n + 1")));
        source.Add("sub.lsb", Script(
            Calc("n = 999"), Label("entry"),
            Variable("n", OperandType.Integer, VariableScope.Local, "2"),
            Variable("shared", OperandType.String, VariableScope.AutoDestroy, "@ParamStr[0]"),
            Call("inner.lsb", "", "123"),
            Calc("@Result = @ParamStr[0] ++ shared ++ n")));
        source.Add("inner.lsb", Script(Calc("shared = shared ++ @ParamStr[0]"), Calc("n = 10")));
        var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        Assert.Equal(VmState.Completed, vm.State);
        Assert.Equal(11, vm.Expressions.Evaluator.Evaluate("n").AsInt());
        Assert.Equal("outerouter1232", vm.Expressions.Evaluator.Evaluate("out").AsString());
        Assert.Null(vm.Expressions.Variables.Find("shared"));
        Assert.Equal(0, vm.StackDepth);
    }
    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 20)]
    public void TimerInterruptsWaitUnlessStopEventIsSet(bool stopEvents, long dispatchAt)
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(Variable("ready", OperandType.Boolean, VariableScope.Global, "FALSE"),
            Wait("Not(ready)", 20, stopEvents), Calc("ready = TRUE")));
        source.Add("timer.lsb", Script(Calc("ready = TRUE")));
        var vm = new LmVm(source); vm.Start("main.lsb");
        var timer = vm.Scene.Create("clock", SceneObjectKind.Timer);
        vm.SetProperty("clock", PropertyType.PR_DELAY, 10); vm.SetProperty("clock", PropertyType.PR_ONNOTIFY, "timer.lsc");
        vm.SetProperty("clock", PropertyType.PR_AUTOSCRAP, true);
        var dispatches = new List<VmTraceEntry>(); vm.Diagnostics.Trace += e => { if (e.Kind == "dispatch") dispatches.Add(e); };
        vm.Update(0); Assert.Equal(VmState.Waiting, vm.State);
        vm.Update(9); Assert.Empty(dispatches);
        vm.Update(10); vm.Update(20);
        Assert.Equal(dispatchAt, Assert.Single(dispatches).TimeMs);
        Assert.True(vm.Expressions.Evaluator.Evaluate("ready").AsBool());
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.Throws<ArgumentOutOfRangeException>(() => vm.Update(19));
    }
    [Fact]
    public void EventBatchesCanInterruptAWaitingHandlerAndRestoreItsParameters()
    {
        var source = new MemoryScriptSource();
        var text = new TpWord();
        text.Glyphs.Add(new EventGlyph(Str("A"))); text.Glyphs.Add(new EventGlyph(Str("\u0001B"))); text.Glyphs.Add(new EventGlyph(Str("C")));
        text.Glyphs.Add(new CharacterGlyph(Str("x")));
        source.Add("main.lsb", Script(Variable("log", OperandType.String, VariableScope.Global, "\"\""), Text(text), Wait("TRUE", 100)));
        var test = Command(CommandType.If, ("Calc", ExpressionParser.Parse("@ParamStr[0] == \"A\"")));
        var start = Calc("log = log ++ @ParamStr[0] ++ \"0\""); start.Indent = 1;
        var wait = Wait("TRUE", 50); wait.Indent = 1;
        var end = Calc("log = log ++ @ParamStr[0] ++ \"1\""); end.Indent = 1;
        var branch = Command(CommandType.Else);
        var others = Calc("log = log ++ @ParamStr[0]"); others.Indent = 1;
        source.Add("notify.lsb", Script(test, start, wait, end, branch, others));
        var vm = new LmVm(source, new() { InstantText = true });
        var message = vm.Scene.Create("message", SceneObjectKind.Message); vm.SetProperty(message.Name, PropertyType.PR_ONNOTIFY, "notify.lsc");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.Update(2);
        Assert.Equal("A0BC", vm.Expressions.Evaluator.Evaluate("log").AsString());
        vm.Update(51);
        Assert.Equal("A0BCA1", vm.Expressions.Evaluator.Evaluate("log").AsString());
        Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void MessageTargetConditionsFilterBothTextAndEventsByComponentName()
    {
        var word = LiveMaker.Core.Formats.Lns.LnsCompiler.Compile("<EVENT VALUE=READY END><IF TARGET=TRUE>no</IF><IF TARGET=\"alt\\nmessage\">yes</IF><IF TARGET=\"!message\\nother\"><EVENT VALUE=NEVER END></IF><IF TARGET=!other>!</IF>");
        var scripts = new MemoryScriptSource();
        scripts.Add("main.lsb", Script(Variable("log", OperandType.String, VariableScope.Global, "\"\""), Text(word, true)));
        scripts.Add("notify.lsb", Script(Calc("log = log ++ @ParamStr[0]")));
        using var vm = new LmVm(scripts, new() { InstantText = true });
        var owner = vm.Scene.Create("message", SceneObjectKind.Message);
        vm.SetProperty(owner.Name, PropertyType.PR_ONNOTIFY, "notify.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.Update(2); vm.Update(3);
        Assert.Equal("READY", vm.Expressions.Evaluator.Evaluate("log").AsString());
        Assert.Equal("yes!", owner.TextPlayback!.VisibleText);
    }

    [Fact]
    public void GlyphClockPageClicksAndEmptyEndAreIndependent()
    {
        var text = new TpWord();
        text.Glyphs.Add(new CharacterGlyph(Str("a")) { TextSpeed = 50 });
        text.Glyphs.Add(new CharacterGlyph(Str("b")) { TextSpeed = 50 });
        text.Glyphs.Add(new ReturnGlyph(TextBreak.Page));
        text.Glyphs.Add(new EventGlyph(Str("\x01"))); text.Glyphs.Add(new CharacterGlyph(Str("c")));
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Text(text, true)));
        var vm = new LmVm(source); var pages = new List<VmTraceEntry>();
        vm.Diagnostics.Trace += e => { if (e.Kind == "page") pages.Add(e); };
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        Assert.Equal("a", vm.GetProperty("message", PropertyType.PR_TEXT).AsString());
        vm.Update(49); Assert.Empty(pages);
        vm.Update(50); Assert.Equal("ab\r\n", vm.GetProperty("message", PropertyType.PR_TEXT).AsString());
        vm.Update(100); Assert.Equal("ab", Assert.Single(pages).Detail);
        vm.AutoInput(); vm.Update(101); vm.Update(102);
        Assert.Equal(["ab", "c"], pages.Select(p => p.Detail));
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, e => e.Kind == "event");
        Assert.Equal(VmState.Waiting, vm.State);
        vm.AdvanceText(vm.Scene.Find("message")!); vm.Update(103);
        Assert.Equal(VmState.Completed, vm.State);
    }
    [Fact]
    public void EventOnlyPageExposesItsReturnToTheScriptBeforeThePageBreakPlays()
    {
        var word = new TpWord(); word.Glyphs.Add(new EventGlyph(Str("\x01PAUSE")));
        word.Glyphs.Add(new ReturnGlyph(TextBreak.Page)); word.Glyphs.Add(new CharacterGlyph(Str("x")));
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Text(word, true)));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        Assert.Equal("\r\n", vm.GetProperty("message", PropertyType.PR_TEXT).AsString());
        Assert.Equal("", vm.Scene.Find("message")!.TextPlayback!.VisibleText);
        Assert.True(vm.GetProperty("message", PropertyType.PR_TEXTPAUSED).AsBool());
    }

    [Fact]
    public void NumericBranchesUseInstructionIndicesAndEndSentinelMeansEof()
    {
        var source = new MemoryScriptSource();
        var condition = Command(CommandType.While, ("Calc", ExpressionParser.Parse("i < 3")), ("End", uint.MaxValue));
        source.Add("main.lsb", Script(Variable("i", OperandType.Integer, VariableScope.Global, "0"), condition,
            Command(CommandType.WhileLoop, ("Calc", ExpressionParser.Parse("i = i + 1")), ("Start", 1u))));
        var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        Assert.Equal(3, vm.Expressions.Evaluator.Evaluate("i").AsInt()); Assert.Equal(VmState.Completed, vm.State);
    }
    [Fact]
    public void InstructionLimitStopsNonYieldingLoopAndReportsItsLocation()
    {
        var source = new MemoryScriptSource(); source.Add("loop.lsb", Script(Command(CommandType.Jump, ("Page", new LabelReference(Str("loop.lsb"), 0)), ("Calc", ExpressionParser.Parse("TRUE")))));
        var vm = new LmVm(source, new() { InstructionsPerUpdate = 30 }); var trace = new List<VmTraceEntry>(); vm.Diagnostics.Trace += trace.Add;
        vm.Start("loop.lsb"); vm.Update(0);
        Assert.Equal(30, vm.InstructionCount); Assert.True(vm.InstructionBudgetExhausted);
        Assert.Equal("loop.lsb", Assert.Single(trace, e => e.Kind == "suspected-loop").Location!.Script);
    }
    internal static LsbString Str(string value) => LsbString.FromText(value, Encoding.UTF8);
    internal static LsbCommand Command(CommandType type, params (string Key, object Value)[] fields)
    {
        var command = new LsbCommand { Type = type, NotUpdate = 1, LineNumber = 987 };
        foreach (var (key, value) in fields) command.Arguments[key] = value;
        return command;
    }
    internal static LsbScript Script(params LsbCommand[] commands) { var script = new LsbScript(); script.Commands.AddRange(commands); return script; }
    internal static LsbCommand Calc(string expression) => Command(CommandType.Calc, ("Calc", ExpressionParser.Parse(expression)));
    internal static LsbCommand Variable(string name, OperandType type, VariableScope scope, string initial) => Command(CommandType.VarNew,
        ("Name", Str(name)), ("Type", (byte)type), ("Scope", (byte)scope), ("InitVal", ExpressionParser.Parse(initial)));
    internal static LsbCommand Label(string name) => Command(CommandType.Label, ("Name", Str(name)));
    internal static LsbCommand Call(string target, string result, params string[] arguments) => Command(CommandType.Call,
        ("Page", new LabelReference(Str(target), 0)), ("Result", Str(result)), ("Calc", ExpressionParser.Parse("TRUE")), ("Params", arguments.Select(ExpressionParser.Parse).ToList()));
    internal static LsbCommand Wait(string condition, int time, bool stop = false) => Command(CommandType.Wait,
        ("Calc", ExpressionParser.Parse(condition)), ("Time", ExpressionParser.Parse(time.ToString(System.Globalization.CultureInfo.InvariantCulture))), ("StopEvent", ExpressionParser.Parse(stop ? "TRUE" : "FALSE")));
    internal static LsbCommand Text(TpWord text, bool wait = false) => Command(CommandType.TextIns,
        ("Text", text), ("Target", ExpressionParser.Parse("\"message\"")), ("Wait", ExpressionParser.Parse(wait ? "TRUE" : "FALSE")));
}
