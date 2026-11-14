using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Host;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Expressions;

public sealed class ExtendedFunctionTests
{
    [Fact]
    public void PushVarUsesNamesAndCurrentScopeAndSurvivesCallReturn()
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(Variable("v", OperandType.Integer, VariableScope.Global, "11"), Call("sub.lsb", ""), Calc("v=99"), Calc("PopVar()")));
        source.Add("sub.lsb", Script(Variable("v", OperandType.Integer, VariableScope.Local, "22"), Calc("PushVar(\"v\",\"missing\")")));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        Assert.Empty(vm.Diagnostics.Errors); Assert.Equal(22, vm.Expressions.Variables.Find("v")!.Variable.Get().AsInt());
        Assert.Empty(vm.Expressions.Variables.ValueStack); Assert.Single(vm.Expressions.Variables.Entries);
    }

    [Fact]
    public void PushVarGroupsAreLifoDeepCopiesAndPopCanRecreateADeletedOrRetypedVariable()
    {
        var runtime = new ExpressionRuntime(); var array = runtime.Variables.Declare("a", OperandType.String, VariableScope.Global, () => "汉字");
        array.Resize(2, 2); array.Set("last", 3); runtime.Evaluator.Evaluate("PushVar(\"a\")");
        runtime.Evaluator.Evaluate("a[1,1]=\"changed\""); runtime.Evaluator.Evaluate("PushVar(\"a\")");
        runtime.Variables.Delete("a"); runtime.Variables.Declare("a", OperandType.Integer, VariableScope.Local, () => 42);
        runtime.Evaluator.Evaluate("PopVar()"); Assert.Equal("changed", runtime.Evaluator.Evaluate("a[1,1]").AsString());
        runtime.Evaluator.Evaluate("PopVar()"); Assert.Equal("last", runtime.Evaluator.Evaluate("a[1,1]").AsString());
        Assert.Equal("汉字", runtime.Evaluator.Evaluate("a[0,0]").AsString()); Assert.Equal(new[] { 2, 2 }, runtime.Variables.Find("a")!.Variable.Dimensions);
        Assert.True(runtime.Evaluator.Evaluate("PopVar()").AsBool()); Assert.True(runtime.Evaluator.Evaluate("PushVar(\"missing\")").AsBool());
        Assert.Empty(Assert.Single(runtime.Variables.ValueStack));
    }

    [Fact]
    public void NativePushVarGroupsAndUnicodeCompanionRoundTripIndependentlyOfStatus()
    {
        using var fixture = new FunctionFixture(); var vm = fixture.Vm; var eval = vm.Expressions.Evaluator;
        vm.Expressions.Variables.Declare("durable", OperandType.Integer, VariableScope.Status, () => 3);
        eval.Evaluate("PushVar(\"n\",\"a\")"); eval.Evaluate("n=99"); eval.Evaluate("PushVar(\"s\")");
        vm.SaveGame(7, "stack");
        var native = vm.Saves!.File.Entries.Single(e => e.Name == "GAMESAVEDATA7").Record!;
        Assert.Equal(2, native.Records("VariableStack").Count);
        Assert.Equal(1, native.Records("VariableStack")[0].Records("Variables")[0].Get<int>("Type"));
        var bytes = SaveDataCodec.Write(native);
        Assert.Equal(bytes, SaveDataCodec.Write(SaveDataCodec.ReadGame(bytes, new() { ResolveCommand = (_, _) => SaveCommandKind.Wait })));
        eval.Evaluate("PopVar()"); eval.Evaluate("PopVar()"); eval.Evaluate("n=123"); eval.Evaluate("durable=8");
        Assert.True(vm.LoadGame(7)); Assert.Equal(99, eval.Evaluate("n").AsInt()); Assert.Equal(8, eval.Evaluate("durable").AsInt());
        eval.Evaluate("PopVar()"); eval.Evaluate("PopVar()"); Assert.Equal(41, eval.Evaluate("n").AsInt());
        // Force a native-only import as well, without relying on a companion JSON value stack.
        var store = new VmSaveStore(new()); store.File.Entries.Add(new() { Name = "GAMESAVEDATA9", Data = bytes });
        vm.AttachSaves(store); Assert.True(vm.LoadGame(9)); Assert.Equal(2, vm.Expressions.Variables.ValueStack.Count);
        eval.Evaluate("PopVar()"); eval.Evaluate("PopVar()"); Assert.Equal(41, eval.Evaluate("n").AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void DbCursorFailuresDirectAccessAndSortHaveIndependentState()
    {
        using var fixture = new FunctionFixture(); var e = fixture.Vm.Expressions.Evaluator;
        Assert.True(e.Evaluate("DBSetRecNo(-1)").AsBool()); Assert.Equal(-1, e.Evaluate("DBGetRecNo()").AsInt());
        Assert.False(e.Evaluate("DBFindNext()").AsBool()); Assert.True(e.Evaluate("DBFindLast()").AsBool());
        Assert.False(e.Evaluate("DBFindNext()").AsBool()); Assert.Equal(1, e.Evaluate("DBGetRecNo()").AsInt());
        Assert.False(e.Evaluate("DBLocate(\"name\",\"missing\")").AsBool()); Assert.Equal(1, e.Evaluate("DBGetRecNo()").AsInt());
        Assert.Equal(100, e.Evaluate("DBDirectGetInt(\"db\",\"name\",\"Taro\",FALSE,FALSE,\"HP\",-1)").AsInt());
        Assert.Equal(1, e.Evaluate("DBGetRecNo()").AsInt()); Assert.Equal("db", e.Evaluate("DBGetActive()").AsString());
        Assert.True(e.Evaluate("DBSort(\"name\",FALSE)").AsBool()); Assert.Equal(1, e.Evaluate("DBGetRecNo()").AsInt());
        Assert.Equal("Taro", e.Evaluate("DBGetStr(\"name\")").AsString()); Assert.True(e.Evaluate("DBFindPrior()").AsBool());
        Assert.Equal("Hanako", e.Evaluate("DBGetStr(\"name\")").AsString());
        Assert.Equal(-5, e.Evaluate("DBDirectGetInt(\"db\",\"name\",\"missing\",FALSE,FALSE,\"HP\",-5)").AsInt());
        Assert.False(e.Evaluate("DBDirectSetInt(\"db\",\"name\",\"missing\",FALSE,FALSE,\"HP\",9)").AsBool());
    }

    [Fact]
    public void DbSchemaCopiesStatusBoundaryAndByteWidthArePreserved()
    {
        using var fixture = new FunctionFixture(); var vm = fixture.Vm; var e = vm.Expressions.Evaluator;
        e.Evaluate("DBCreateTable(\"persistent\",TRUE)"); e.Evaluate("DBAddField(\"name\",PT_STR,3)");
        e.Evaluate("DBInsert(\"あいう\")"); Assert.Equal("あ", e.Evaluate("DBGetStr(\"name\")").AsString());
        Assert.False(e.Evaluate("DBAddField(\"name\",PT_STR,3)").AsBool()); Assert.False(e.Evaluate("DBInsertTable(\"db\")").AsBool());
        e.Evaluate("DBCreateTable(\"persistent\",TRUE)"); Assert.Equal(1, e.Evaluate("DBRecordCount()").AsInt());
        e.Evaluate("DBSetActive(\"db\")"); e.Evaluate("DBSetInt(\"HP\",73)"); vm.SaveGame(0, "tables");
        var column = vm.Saves!.File.Entries.Single(x => x.Name == "STATUSSAVEDATA").Record!.Record("Database").Records("Tables")[0].Records("Columns")[0];
        Assert.Equal(4, column.Get<int>("Width"));
        e.Evaluate("DBSetActive(\"persistent\")"); e.Evaluate("DBSetStr(\"name\",\"abc\")");
        e.Evaluate("DBSetActive(\"db\")"); e.Evaluate("DBSetInt(\"HP\",99)"); vm.LoadGame(0);
        Assert.Equal(73, e.Evaluate("DBGetInt(\"HP\")").AsInt());
        Assert.Equal("abc", e.Evaluate("DBDirectGetStr(\"persistent\",\"name\",\"abc\",FALSE,FALSE,\"name\",\"bad\")").AsString());
        Assert.True(e.Evaluate("DBCopyTable(\"other\",\"name\",\"Taro\")").AsBool());
        Assert.False(e.Evaluate("DBCopyTable(\"db\")").AsBool());
        Assert.Equal(1, e.Evaluate("DBRecordCount(\"other\")").AsInt());
        e.Evaluate("DBCreateTable(\"other\",FALSE)"); Assert.Empty(vm.Expressions.Database.Active!.Fields);
    }

    [Theory]
    [InlineData("ｶﾞｷﾞﾊﾟﾋﾟﾎﾟ", "ガギパピポ")]
    [InlineData("\"'\\`~", "”’￥‘～")]
    [InlineData("ｳﾞ", "ウ゛")]
    [InlineData("A汉字𠀀", "Ａ汉字𠀀")]
    public void WidthConversionUsesNativeCp932PairsWithoutNormalizingOtherUnicode(string narrow, string wide)
    {
        Assert.Equal(wide, LegacyWidthConverter.ToWide(narrow)); Assert.Equal(narrow, LegacyWidthConverter.ToNarrow(wide));
    }

    [Fact]
    public void DateFunctionsUseDelphiEpochLeapDatesAndLocaleIndependentWeekNames()
    {
        var e = new ExpressionRuntime().Evaluator;
        Assert.Equal(0, e.Evaluate("EncodeDate(1899,12,30)").AsFloat());
        Assert.Equal(29, e.Evaluate("GetDay(EncodeDate(2000,2,29))").AsInt());
        Assert.Equal(1899, e.Evaluate("GetYear(-1.5)").AsInt()); Assert.Equal(12, e.Evaluate("GetHour(-1.5)").AsInt());
        Assert.Equal("Sunday", e.Evaluate("GetWeekStr(EncodeDate(2026,11,15))").AsString());
        Assert.Throws<ArgumentOutOfRangeException>(() => e.Evaluate("EncodeDate(1900,2,29)"));
    }

    [Fact]
    public void DialogCancellationDoesNotModifyOutputAndHeadlessHostHasNoExternalEffects()
    {
        using var fixture = new FunctionFixture(); fixture.Host.Cancel = true; var e = fixture.Vm.Expressions.Evaluator;
        foreach (var name in new[] { "SelectOpenFile", "SelectSaveFile", "SelectDirectory" }) Assert.False(e.Evaluate(name + "(s)").AsBool());
        Assert.Equal("あいうえお", e.Evaluate("s").AsString());
        ISystemHost host = new HeadlessSystemHost(); Assert.Null(host.SelectPath(PathDialogKind.OpenFile, "", ""));
        Assert.False(host.Alert("message")); Assert.False(host.SetImeOpened("edit", true)); Assert.False(host.GetImeOpened("edit"));
        Assert.False(e.Evaluate("SetImeOpened(\"missing\",TRUE)").AsBool());
    }

    [Fact]
    public void NamedCinemaChangesArePerInstanceAndSurvivePlayerSaveLoad()
    {
        using var fixture = new FunctionFixture(); var vm = fixture.Vm; var e = vm.Expressions.Evaluator;
        vm.Scene.Create("second", SceneObjectKind.Cinema); vm.SetProperty("second", PropertyType.PR_SOURCE, "mem:named.lcm");
        e.Evaluate("SetCinemaProp(\"cinema\",\"chara\",COP_SOURCE,\"new.gal\")");
        e.Evaluate("SetCinemaProp(\"cinema\",\"chara\",COP_STARTX,53)"); e.Evaluate("SetCinemaProp(\"cinema\",\"chara\",COP_NAME,\"renamed\")");
        Assert.Equal("original.gal", e.Evaluate("GetCinemaProp(\"second\",\"chara\",COP_SOURCE)").AsString());
        Assert.Equal(53, e.Evaluate("GetCinemaProp(\"cinema\",\"renamed\",COP_STARTX)").AsInt());
        vm.SaveGame(0, "cinema"); vm.LoadGame(0);
        Assert.Equal("new.gal", e.Evaluate("GetCinemaProp(\"cinema\",\"renamed\",COP_SOURCE)").AsString());
        Assert.Equal(53, e.Evaluate("GetCinemaProp(\"cinema\",\"renamed\",COP_STARTX)").AsInt());
        Assert.Empty(vm.Diagnostics.Errors);
    }
}
