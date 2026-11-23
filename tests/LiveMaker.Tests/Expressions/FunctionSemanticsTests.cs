using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;
using LiveMaker.Tests.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Expressions;

/// <summary>One manual-derived observable contract per entry in the native function table.</summary>
public sealed class FunctionSemanticsTests
{
    public static IEnumerable<object[]> Cases =>
    [
        C("IntToStr(87,3)", "087"), C("IntToHex(100,3)", "064"),
        C("GetProp(\"message\",PR_LEFT)", "10"), C("SetProp(\"message\",PR_LEFT,23)", "0", "GetProp(\"message\",PR_LEFT)", "23"),
        C("GetArraySize(a)", "4"), C("Length(\"あ\")", "2"), C("JLength(\"あ\")", "1"),
        C("Copy(s,3,2)", "い"), C("JCopy(s,3,2)", "うえ"), C("Delete(s,3,2)", "0", "s", "あうえお"), C("JDelete(s,3,2)", "0", "s", "あいお"),
        C("Insert(\"かき\",s,3)", "0", "s", "あかきいうえお"), C("JInsert(\"かき\",s,3)", "0", "s", "あいかきうえお"),
        C("CompareStr(\"abc\",\"abc\")", "0"), C("CompareText(\"ABC\",\"abc\")", "0"), C("Pos(\"うえ\",s)", "5"), C("JPos(\"うえ\",s)", "3"),
        C("Trim(\" あい\\n\")", "あい"), C("JTrim(\"　あい\\n\")", "あい"), C("Exists(\"message\")", "TRUE"), C("Not(TRUE)", "FALSE"),
        C("SetArray(a,2,3)", "0", "GetArraySize(a)", "6"), C("FillMem(a,\"x\")", "0", "ArrayToString(a,\"|\")", "x|x|x|x"),
        C("CopyMem(a,b)", "0", "ArrayToString(a,\"|\")", "X|Y|Z|W"), C("GetCheck(\"menu\",0)", "FALSE"),
        C("SetCheck(\"menu\",0,TRUE)", "0", "GetCheck(\"menu\",0)", "TRUE"), C("Random(1)", "0"), C("GetSaveCaption(3)", "chapter"),
        C("ArrayToString(b,\"+\")", "X+Y+Z+W"), C("StringToArray(\"あい\\nうえお\",a)", "0", "ArrayToString(a,\"|\")", "あい|うえお"),
        C("IndexOfStr(b,\"Y\")", "1"), C("SortStr(a)", "0", "ArrayToString(a,\"|\")", "|a|b|b"),
        C("ListCompo(a,LT_MES)", "1", "a[0]", "message"), C("ToClientX(\"message\",25)", "15"), C("ToClientY(\"message\",25)", "5"),
        C("ToScreenX(\"message\",25)", "35"), C("ToScreenY(\"message\",25)", "45"), C("Int(1.23)", "1"), C("Float(\"1.25\")", "1.25"),
        C("Sin(0)", "0"), C("Cos(0)", "1"), C("Tan(0)", "0"), C("ArcSin(0)", "0"), C("ArcCos(1)", "0"), C("ArcTan(0)", "0"),
        C("ArcTan2(0,1)", "0"), C("Hypot(3,4)", "5"), C("IndexOfMenu(\"menu\",\"second\")", "1"),
        C("Abs(-100)", "100"), C("Fabs(-100.5)", "100.5"), C("VarExists(\"n\")", "TRUE"),
        C("EncodeDate(2002,8,10)", "37478"), C("EncodeTime(12,0,0)", "0.5"),
        C("DecodeDate(37478,n,w,z)", "0", "IntToStr(n)++\"/\"++w++\"/\"++z", "2002/8/10"),
        C("DecodeTime(0.5,n,w,z)", "0", "IntToStr(n)++\":\"++w++\":\"++z", "12:0:0"),
        C("GetYear(37478)", "2002"), C("GetMonth(37478)", "8"), C("GetDay(37478)", "10"),
        C("GetHour(0.5)", "12"), C("GetMin(0.010416666666666666)", "15"), C("GetSec(0.00034722222222222224)", "30"),
        C("GetWeek(37478)", "7"), C("GetWeekStr(37480)", "Monday"), C("GetWeekJStr(37480)", "月"),
        C("FixStr(Copy(\"あい\",1,3))", "あ"), C("GetDisplayMode(0,n,w,z,hz)", "TRUE", "IntToStr(n)++\"x\"++w++\":\"++z++\":\"++hz", "640x480:32:60"),
        C("AddArray(a,b)", "8", "a[4]", "X"), C("InsertArray(a,1,b)", "8", "a[1]", "X"), C("DeleteArray(a,1,2)", "2", "ArrayToString(a,\"|\")", "b|b"),
        C("InPrimary(\"message\")", "TRUE"), C("CopyArray(a,b)", "0", "a[1]", "Y"), C("FileExists(\"mem:data.txt\")", "TRUE"),
        C("LoadTextFile(a,\"mem:data.txt\")", "TRUE", "ArrayToString(a,\"|\")", "one||two"),
        C("LowerCase(\"ABC\")", "abc"), C("UpperCase(\"abc\")", "ABC"),
        C("ExtractFilePath(\"画像\\\\背景\\\\BG1.GAL\")", "画像\\背景\\"), C("ExtractFileName(\"画像\\\\背景\\\\BG1.GAL\")", "BG1.GAL"),
        C("ExtractFileExt(\"BG1.GAL\")", ".GAL"), C("IsPathDelimiter(\"画像\\\\BG1.GAL\",5)", "TRUE"), C("AddBackSlash(\"画像\\\\背景\")", "画像\\背景\\"),
        C("ChangeFileExt(\"BG1.GAL\",\".LCM\")", "BG1.LCM"), C("IsDelimiter(\"/\",\"あい/うえお\",5)", "TRUE"),
        C("StringOfChar(\"あ\",5)", "あああああ"), C("StringReplace(\"ABCabc\",\"A\",\"X\",TRUE,TRUE)", "XBCXbc"),
        C("AssignTemp(\"n\")", "TRUE", "@Temp", "41"), C("HanToZen(\"今日は2月15日だ!\")", "今日は２月１５日だ！"),
        C("ZenToHan(\"今日は２月１５日だ！\")", "今日は2月15日だ!"),
        C("DBCreateTable(\"new\",TRUE)", "TRUE", "DBGetActive()", "new"), C("DBSetActive(\"other\")", "TRUE", "DBGetActive()", "other"),
        C("DBAddField(\"MP\",PT_INT,0)", "TRUE", "DBGetInt(\"MP\")", "0"), C("DBSetRecNo(1)", "TRUE", "DBGetStr(\"name\")", "Hanako"),
        C("DBInsert(\"Jiro\",55,2.5,TRUE)", "TRUE", "DBGetInt(\"HP\")", "55"), C("DBDelete()", "TRUE", "DBGetStr(\"name\")", "Hanako"),
        C("DBGetInt(\"HP\")", "100"), C("DBSetInt(\"HP\",73)", "TRUE", "DBGetInt(\"HP\")", "73"),
        C("DBGetFloat(\"rate\")", "1.25"), C("DBSetFloat(\"rate\",2.5)", "TRUE", "DBGetFloat(\"rate\")", "2.5"),
        C("DBGetBool(\"male\")", "TRUE"), C("DBSetBool(\"male\",FALSE)", "TRUE", "DBGetBool(\"male\")", "FALSE"),
        C("DBGetStr(\"name\")", "Taro"), C("DBSetStr(\"name\",\"太郎\")", "TRUE", "DBGetStr(\"name\")", "太郎"), C("DBRecordCount()", "2"),
        C("DBFindFirst()", "TRUE", "DBGetRecNo()", "0"), C("DBFindLast()", "TRUE", "DBGetRecNo()", "1"),
        C("DBFindNext()", "TRUE", "DBGetRecNo()", "1"), C("DBFindPrior()", "FALSE", "DBGetRecNo()", "0"),
        C("DBLocate(\"name\",\"han\",TRUE,TRUE)", "TRUE", "DBGetRecNo()", "1"),
        C("DBLoadTsvFile(\"mem:table.tsv\")", "TRUE", "DBGetInt(\"number\")", "7"),
        C("DBDirectGetInt(\"db\",\"name\",\"Taro\",FALSE,FALSE,\"HP\",-1)", "100"),
        C("DBDirectSetInt(\"db\",\"name\",\"Taro\",FALSE,FALSE,\"HP\",73)", "TRUE", "DBGetInt(\"HP\")", "73"),
        C("DBDirectGetFloat(\"db\",\"name\",\"Taro\",FALSE,FALSE,\"rate\",0)", "1.25"),
        C("DBDirectSetFloat(\"db\",\"name\",\"Taro\",FALSE,FALSE,\"rate\",2.5)", "TRUE", "DBGetFloat(\"rate\")", "2.5"),
        C("DBDirectGetBool(\"db\",\"name\",\"Taro\",FALSE,FALSE,\"male\",FALSE)", "TRUE"),
        C("DBDirectSetBool(\"db\",\"name\",\"Taro\",FALSE,FALSE,\"male\",FALSE)", "TRUE", "DBGetBool(\"male\")", "FALSE"),
        C("DBDirectGetStr(\"db\",\"HP\",100,FALSE,FALSE,\"name\",\"\")", "Taro"),
        C("DBDirectSetStr(\"db\",\"HP\",100,FALSE,FALSE,\"name\",\"太郎\")", "TRUE", "DBGetStr(\"name\")", "太郎"),
        C("DBCopyTable(\"other\",\"name\",\"Taro\")", "TRUE", "DBRecordCount(\"other\")", "1"),
        C("DBDeleteTable(\"other\")", "TRUE", "DBGetTableCount()", "1"), C("DBInsertTable(\"other\")", "TRUE", "DBRecordCount()", "4"),
        C("DBCopy(\"other\")", "TRUE", "DBRecordCount(\"other\")", "3"), C("DBClearTable()", "TRUE", "DBGetTableCount()", "0"),
        C("DBSort(\"name\",FALSE)", "TRUE", "DBGetStr(\"name\")", "Hanako"), C("DBGetActive()", "db"), C("DBGetRecNo()", "0"),
        C("DBClearRecord()", "TRUE", "DBRecordCount()", "0"), C("SetWallPaper(\"\",2)", "TRUE", "host", "wall::2"),
        C("Min(12,45)", "12"), C("Max(12,45)", "45"), C("Fmin(12.3,45.6)", "12.3"), C("Fmax(12.3,45.6)", "45.6"),
        C("GetVarType(s)", "4"), C("GetEnabled(\"menu\",0)", "TRUE"), C("SetEnabled(\"menu\",0,FALSE)", "0", "GetEnabled(\"menu\",0)", "FALSE"),
        C("AddDelimiter(\"+\",\"text\")", "text+"), C("ListSaveCaption(a,n)", "2", "ArrayToString(a,\"|\")", "chapter|later"),
        C("OpenUrl(\"https://example.invalid\")", "TRUE", "host", "url:https://example.invalid"),
        C("Calc(\"n=n+1\")", "TRUE", "n", "42"), C("SaveScreen(\"mem:shot.gal\")", "TRUE", "FileExists(\"mem:shot.gal\")", "TRUE"),
        C("StrToIntDef(\"$100\",0)", "256"), C("StrToFloatDef(\"xxx\",0.5)", "0.5"), C("GetVisible(\"menu\",0)", "TRUE"),
        C("SetVisible(\"menu\",0,FALSE)", "0", "GetVisible(\"menu\",0)", "FALSE"),
        C("GetHistoryCount(\"\")", "0"), C("GetHistoryMaxCount(\"\")", "100"), C("SetHistoryMaxCount(\"\",12)", "0", "GetHistoryMaxCount(\"\")", "12"),
        C("GetGroupIndex(\"menu\",0)", "0"), C("GetSelected(\"menu\",0)", "FALSE"), C("SetSelected(\"menu\",0,TRUE)", "0", "GetSelected(\"menu\",0)", "TRUE"),
        C("SelectOpenFile(s,\"Text|*.txt\")", "TRUE", "s", "C:\\selected\\file.txt"), C("SelectSaveFile(s,\"Text|*.txt\")", "TRUE", "s", "C:\\selected\\file.txt"),
        C("SelectDirectory(s)", "TRUE", "s", "C:\\selected\\"), C("ExtractFile(b,FALSE,\"out\")", "TRUE", "host", "extract:X|Y|Z|W:False:out"),
        C("Chr(65)", "A"), C("Ord(\"A\")", "65"), C("InCabinet(\"stored\")", "TRUE"),
        C("PushVar(\"n\")", "TRUE", "stack", "1"), C("PopVar()", "TRUE", "n", "17"), C("DeleteStack(0)", "TRUE", "depth", "0"),
        C("CopyFile(\"mem:data.txt\",\"save:copy\")", "TRUE", "FileExists(\"save:copy\")", "TRUE"),
        C("DBGetTableCount()", "2"), C("DBGetTable(0,s,flag)", "TRUE", "s", "db"),
        C("CreateObject(LT_BOX,\"box\",\"message\")", "TRUE", "Exists(\"box\")", "TRUE"), C("DeleteObject(\"message\")", "TRUE", "Exists(\"message\")", "FALSE"),
        C("GetItem(\"menu\",1)", "second"), C("UniqueArray(a)", "3", "ArrayToString(a,\"|\")", "b||a"),
        C("TrimArray(a)", "3", "ArrayToString(a,\"|\")", "b|a|b"), C("GetImeOpened(\"edit\")", "FALSE"),
        C("SetImeOpened(\"edit\",TRUE)", "TRUE", "GetImeOpened(\"edit\")", "TRUE"), C("Alert(\"OK\")", "TRUE", "host", "alert:OK"),
        C("GetCinemaProp(\"cinema\",\"chara\",COP_SOURCE)", "original.gal"),
        C("SetCinemaProp(\"cinema\",\"chara\",COP_SOURCE,\"new.gal\")", "0", "GetCinemaProp(\"cinema\",\"chara\",COP_SOURCE)", "new.gal")
    ];

    private static object[] C(string expression, string expected, string? after = null, string? result = null) =>
        [Enum.Parse<CalcFunction>(expression[..expression.IndexOf('(', StringComparison.Ordinal)]), expression, expected, after ?? "", result ?? ""];

    [Fact]
    public void InventoryCoversEveryNativeFunctionExactlyOnce()
    {
        Assert.Equal(171, Enum.GetValues<CalcFunction>().Length);
        Assert.Equal(Enum.GetValues<CalcFunction>(), Cases.Select(c => (CalcFunction)c[0]));
        Assert.Equal(64, AppendixAcceptanceTests.AllCommandCases.Count());
    }

    [Fact]
    public void EmptyComponentEnumerationReturnsZeroButLeavesOneReadableEmptyName()
    {
        using var vm = new LmVm(new MemoryScriptSource());
        vm.Expressions.Variables.Declare("names", OperandType.String, VariableScope.Global, () => "stale");
        vm.Scene.Create("group", SceneObjectKind.Box);
        vm.Scene.Create("first", SceneObjectKind.Image, "group");
        vm.Scene.Create("second", SceneObjectKind.Image, "group");
        var eval = vm.Expressions.Evaluator;
        const string list = "ListCompo(names, LT_NONE, \"group\")";
        Assert.Equal(2, eval.Evaluate(list).AsInt());
        vm.Scene.Delete("first"); vm.Scene.Delete("second");

        Assert.Equal(0, eval.Evaluate(list).AsInt());
        Assert.Equal(1, eval.Evaluate("GetArraySize(names)").AsInt());
        Assert.Equal("", eval.Evaluate("names[0]").AsString());
        Assert.Throws<ExpressionEvaluationException>(() => eval.Evaluate("names[1]"));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ManualContractAndConcreteDispatch(CalcFunction function, string expression, string expected, string after, string postcondition)
    {
        using var fixture = new FunctionFixture(); var vm = fixture.Vm;
        if (function == CalcFunction.PopVar) { vm.Expressions.Variables.Find("n")!.Variable.Set(17); vm.Expressions.Variables.PushValues(["n"]); vm.Expressions.Variables.Find("n")!.Variable.Set(99); }
        Assert.Equal(expected, vm.Expressions.Evaluator.Evaluate(expression).AsString());
        if (after.Length > 0)
        {
            var actual = after switch { "host" => fixture.Host.Last, "stack" => vm.Expressions.Variables.ValueStack.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "depth" => vm.StackDepth.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => vm.Expressions.Evaluator.Evaluate(after).AsString() };
            Assert.Equal(postcondition, actual);
        }
        Assert.Empty(vm.Diagnostics.Errors); Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Kind == "func");
    }
}
