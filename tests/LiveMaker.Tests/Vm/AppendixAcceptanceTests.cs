using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.Cinema;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

/// <summary>Independent Appendix A inventory, executable dispatch guards and manual-derived semantics.</summary>
public sealed class AppendixAcceptanceTests
{
    private const string Commands = "Calc Jump Wait Label Call If TextIns VarNew VarDel SetProp Else Elseif ObjDel ImgNew Exit WhileInit While WhileLoop GetProp BoxNew Sound Flip TileNew PCReset PropMotion MesNew Menu MovieStop LoadCabinet Caption Button Timer Break GaugeNew Cinema SliderNew CallHist SaveCabinet PrevMenuNew MediaPlay CGCaption ClrHist FormatHist TextClr DoEvent Continue EditNew GameSave GameLoad Terminate ScrollbarNew Movie MenuClose";
    private const string Functions = "GetProp AddDelimiter Not AddArray SetProp ArrayToString Random VarExists Max StringToArray TrimArray SetArray Min Exists JPos JCopy GetArraySize StringReplace ExtractFileName Length ChangeFileExt Int Copy IntToStr IndexOfStr IsDelimiter JLength SetCheck InPrimary ExtractFileExt Pos ListCompo StrToIntDef UpperCase SetEnabled SaveScreen Float GetHistoryCount IndexOfMenu GetSelected GetDisplayMode FileExists SetHistoryMaxCount Delete Calc ToScreenY Ord JDelete FillMem JInsert InCabinet CopyArray SetSelected CreateObject Abs LoadTextFile CompareText Trim CopyFile DBGetTableCount DBGetTable DBDeleteTable GetSaveCaption FixStr AssignTemp GetGroupIndex ToScreenX ExtractFile DBCreateTable DBLoadTsvFile StringOfChar Chr DeleteStack SetVisible GetVisible GetEnabled DeleteArray SetWallPaper OpenUrl GetItem CopyMem";
    private const string Events = "PAUSE SELECT MENU NOREPAGE TEXTPAUSE ANIMEON ANIMEOFF CHANGECG CREATECG DELETECG CGBASEDIR NAMELABEL FACE MESON MESOFF WAIT WAITPLAY PLAYSND STOPSND PAUSEMEDIA RESUMEMEDIA CHGVOL MENUENABLED MENUDISABLED CLEARHIST PLAYMOVIE STOPMOVIE LOCK UNLOCK INPTEXT SETWALL OPENURL TEXTCLEAR QUAKE QUAKESTOP SAVELOADENABLE SAVELOADDISABLE CGCHARNEW CGCHARCHG MESEND MOTION REPLAYSND";
    public static IEnumerable<object[]> CommandCases => Commands.Split(' ').Select(n => new object[] { Enum.Parse<CommandType>(n) });
    public static IEnumerable<object[]> FunctionCases => (Functions + " DBDirectGetStr").Split(' ').Select(n => new object[] { n });
    public static IEnumerable<object[]> EventCases => Events.Split(' ').Select(n => new object[] { n });
    public static readonly CommandType[] DeferredGraphicalCommands = [CommandType.ParticleNew, CommandType.FireNew, CommandType.MemoNew, CommandType.MapImgNew, CommandType.WaveNew];
    public static IEnumerable<object[]> AllCommandCases => Enum.GetValues<CommandType>().Except(DeferredGraphicalCommands).Select(c => new object[] { c });

    [Fact]
    public void AppendixInventoryHas53Commands81CompiledFunctionsAnd42TemplateEvents()
    {
        Assert.Equal(53, CommandCases.Count()); Assert.Equal(81, Functions.Split(' ').Distinct().Count()); Assert.Equal(42, EventCases.Count());
    }
    [Fact]
    public void SampleStaticInventoryMatchesAppendixAndEveryEventHasAGameHandlerBranch()
    {
        using var files = GameFileSystem.Open(TestResources.SampleGameDirectory);
        var scripts = new VfsScriptSource(files, new());
        var corpus = files.Archive!.Entries.Where(e => e.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)).Select(e => (e.Name, scripts.Load(e.Name))).ToArray();
        var survey = GameSurvey.AnalyzeScripts(corpus);
        Assert.Equal(Commands.Split(' ').Order(StringComparer.Ordinal), survey.CommandCounts.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Functions.Split(' ').Order(StringComparer.Ordinal), survey.CompiledFunctions.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "DBDirectGetStr" }, survey.SourceFunctions.Keys);
        var events = survey.PrefixedEvents.Keys.Concat(survey.UnprefixedEvents.Keys).Where(n => n.Length > 0).Distinct().ToArray();
        Assert.Equal(20, events.Length);
        var handler = scripts.Load("ノベルシステム\\メッセージボックス\\イベント.lsb");
        var literals = handler.Commands.SelectMany(c => c.Expressions()).SelectMany(e => e.Operations).SelectMany(o => o.Operands)
            .OfType<Operand.String>().Select(s => s.Value.Text).ToHashSet(StringComparer.Ordinal);
        Assert.All(events, name => { Assert.Contains(name, Events.Split(' ')); Assert.Contains(name, literals); });
    }
    [Theory]
    [MemberData(nameof(AllCommandCases))]
    public void EveryAppendixCommandExecutesWithoutAnUnimplementedDispatch(CommandType type)
    {
        var command = Command(type, ("Name", Str("v")), ("VarName", Str("v")), ("Type", (byte)OperandType.Integer), ("Scope", (byte)0),
            ("Result", Str("")), ("Params", new List<LiveParser>()), ("Start", 1u), ("End", uint.MaxValue), ("AllClear", (byte)0),
            ("Page", new LabelReference(Str("end.lsb"), 0)), ("Targets", new List<LiveParser>()), ("Text", new TpWord()),
            ("Calc", ExpressionParser.Parse("TRUE")), ("Time", ExpressionParser.Parse("1")), ("Caption", ExpressionParser.Parse("\"save\"")),
            ("Target", ExpressionParser.Parse("\"message\"")), ("ObjName", ExpressionParser.Parse("\"message\"")), ("ObjProp", ExpressionParser.Parse("PR_LEFT")));
        command.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse("\"object\"")));
        if (type is CommandType.ObjDel or CommandType.FormatHist or CommandType.PropMotion) command.Arguments["Name"] = ExpressionParser.Parse("\"motion\"");
        if (type == CommandType.GameSave) command.Arguments["Page"] = Str("");
        using var vm = NewVm(Script(command)); vm.Start("main.lsb"); vm.Update(0);
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Kind is "cmd" or "func" or "event");
        Assert.Equal(1, vm.Coverage!.Report([("main.lsb", Script(command))]).Commands.Executed[type.ToString()]);
    }
    [Theory]
    [MemberData(nameof(FunctionCases))]
    public void EveryAppendixFunctionReachesAConcreteImplementation(string function)
    {
        var args = function switch
        {
            "GetProp" => "\"message\",PR_LEFT", "SetProp" => "\"message\",PR_LEFT,1",
            "AddArray" or "CopyArray" or "CopyMem" => "a,b", "SetArray" => "a,2", "TrimArray" => "a,0", "DeleteArray" => "a,0,1",
            "ArrayToString" => "a", "StringToArray" => "\"a,b\",a,\",\"", "GetArraySize" => "a", "FillMem" => "a,1",
            "Delete" or "JDelete" => "s,1,1", "JInsert" => "\"x\",s,1", "IndexOfStr" => "a,\"x\"",
            "ListCompo" => "a", "LoadTextFile" => "a,\"missing.txt\"", "DBGetTable" => "0,s,flag",
            "DBDirectGetStr" => "\"missing\",\"key\",\"value\",FALSE,FALSE,\"text\",\"fallback\"",
            "GetDisplayMode" => "0,v,w,bp,hz", "CreateObject" => "LT_BOX,\"created\"", "Calc" => "\"1+2\"",
            "SetHistoryMaxCount" => "\"\",3", "AssignTemp" => "\"v\"", "ExtractFile" => "a,FALSE,\"destination\"",
            "CopyFile" => "\"missing\",\"mem:copy\"", "SaveScreen" => "\"mem:capture.gal\"",
            "SetCheck" or "SetVisible" or "SetEnabled" or "SetSelected" => "\"menu\",0,TRUE",
            "GetCheck" or "GetVisible" or "GetEnabled" or "GetSelected" or "GetGroupIndex" or "GetItem" => "\"menu\",0",
            "IndexOfMenu" => "\"menu\",\"first\"", "SetWallPaper" => "\"\",0", "OpenUrl" => "\"https://example.invalid\"",
            "DBLoadTsvFile" => "\"missing.tsv\"", "DBCreateTable" => "\"db\"", "DBDeleteTable" => "\"missing\"",
            "DBGetTableCount" => "", "GetSaveCaption" or "DeleteStack" => "0",
            "GetHistoryCount" => "\"\"", "Exists" or "InPrimary" or "InCabinet" => "\"message\"",
            "ToScreenX" or "ToScreenY" => "\"message\",3",
            "Abs" or "Int" or "Float" or "Not" or "Random" or "Chr" or "IntToStr" => "1",
            "Min" or "Max" => "1,2", "Copy" or "JCopy" => "\"abc\",1,2", "IsDelimiter" => "\",\",\"a,b\",2",
            "StringReplace" => "\"aba\",\"a\",\"x\",TRUE,FALSE", "StringOfChar" => "\"x\",2",
            "CompareText" or "JPos" or "Pos" => "\"a\",\"abc\"", "StrToIntDef" => "\"2\",0",
            "AddDelimiter" or "ChangeFileExt" => "\"a\",\"b\"", _ => "\"a\""
        };
        using var vm = NewVm(Script(Calc(function + "(" + args + ")"))); vm.Start("main.lsb"); vm.Update(0);
        Assert.Empty(vm.Diagnostics.Errors); Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Kind == "func");
        Assert.Equal(1, vm.Coverage!.Counts.CompiledFunctions);
    }
    [Theory]
    [MemberData(nameof(EventCases))]
    public void EveryTemplateEventDispatchesNameAndParametersWithoutFallback(string name)
    {
        var text = new TpWord(); text.Glyphs.Add(new EventGlyph(Str("\x01" + name + "\r\nargument")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(text), Wait("TRUE", 100)));
        scripts.Add("handler.lsb", Script(Calc("s = @ParamStr[0] ++ \":\" ++ @ParamStr[1]")));
        using var vm = new LmVm(scripts, new() { CollectCoverage = true });
        vm.Expressions.Variables.Declare("s", OperandType.String, VariableScope.Global, () => "");
        vm.Scene.Create("message", SceneObjectKind.Message); vm.SetProperty("message", PropertyType.PR_ONNOTIFY, "handler.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.Update(2);
        Assert.Equal(name + ":argument", Eval(vm, "s").AsString()); Assert.Empty(vm.Diagnostics.Errors); Assert.Empty(vm.Diagnostics.Unimplemented);
        Assert.Equal(1, vm.Coverage!.Counts.TextEvents);
    }

    // The following 28 cases close the previous dynamic coverage gaps. Sources: calc.html,
    // media.html, text.html, interface.html, jump.html and the native command/save research.
    [Fact]
    public void AbsReturnsTheIntegerAbsoluteValue()
    { using var vm = NewVm(); Assert.Equal(100, Eval(vm, "Abs(-100)").AsInt()); Assert.Equal(0, Eval(vm, "Abs(0)").AsInt()); }
    [Fact]
    public void AssignTempAliasesTheNamedVariableAndRejectsMissingNames()
    { using var vm = NewVm(); Assert.True(Eval(vm, "AssignTemp(\"v\")").AsBool()); Eval(vm, "@Temp=7"); Assert.Equal(7, Eval(vm, "v").AsInt()); Assert.False(Eval(vm, "AssignTemp(\"absent\")").AsBool()); }
    [Fact]
    public void CompareTextIgnoresAsciiCaseAndReturnsOrderingSign()
    { using var vm = NewVm(); Assert.Equal(0, Eval(vm, "CompareText(\"ABC\",\"abc\")").AsInt()); Assert.True(Eval(vm, "CompareText(\"a\",\"b\")").AsInt() < 0); }
    [Fact]
    public void CopyArrayReplacesDestinationAndDoesNotAliasSource()
    { using var vm = NewVm(); Eval(vm, "CopyArray(a,b)"); Eval(vm, "b[0]=\"changed\""); Assert.Equal("first", Eval(vm, "a[0]").AsString()); Assert.Equal(2, Eval(vm, "GetArraySize(a)").AsInt()); }
    [Fact]
    public void CopyFileOverwritesMemoryAndSaveDestinationsAndReportsMissingSource()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render")); using var vm = NewVm(); vm.Files = files;
        vm.AttachSaves(new(new())); files.WriteAllBytes("mem:src", [1, 2]); files.WriteAllBytes("mem:dst", [9]);
        Assert.True(Eval(vm, "CopyFile(\"mem:src\",\"mem:dst\")").AsBool()); Assert.Equal(new byte[] { 1, 2 }, files.ReadAllBytes("mem:dst"));
        Assert.True(Eval(vm, "CopyFile(\"mem:src\",\"save:dst\")").AsBool()); Assert.Equal(new byte[] { 1, 2 }, files.ReadAllBytes("save:dst"));
        Assert.False(Eval(vm, "CopyFile(\"absent\",\"mem:dst\")").AsBool());
    }
    [Fact]
    public void CopyMemCopiesMatchingStorageAndRejectsMismatchedSize()
    { using var vm = NewVm(); Eval(vm, "CopyMem(a,b)"); Assert.Equal("second", Eval(vm, "a[1]").AsString()); Eval(vm, "SetArray(b,3)"); Assert.Throws<ExpressionEvaluationException>(() => Eval(vm, "CopyMem(a,b)")); }
    [Fact]
    public void CreateObjectUsesNativeKindAndRequestedParent()
    { using var vm = NewVm(); Assert.True(Eval(vm, "CreateObject(LT_BOX,\"child\",\"message\")").AsBool()); Assert.Equal(SceneObjectKind.Box, vm.Scene.Find("child")!.Kind); Assert.Equal("message", vm.Scene.Find("child")!.Parent); }
    [Fact]
    public void DeleteArrayUsesZeroBasedStartAndReturnsRemainingLength()
    { using var vm = NewVm(); Assert.Equal(1, Eval(vm, "DeleteArray(b,0,1)").AsInt()); Assert.Equal("second", Eval(vm, "b[0]").AsString()); }
    [Fact]
    public void DeleteStackRemovesOnlyTheRequestedSuspendedContinuation()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Call("sub.lsb", ""), Calc("v=99")));
        scripts.Add("sub.lsb", Script(Calc("flag=DeleteStack(0)"), Calc("v=7")));
        using var vm = new LmVm(scripts); vm.Expressions.Variables.Declare("v", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Expressions.Variables.Declare("flag", OperandType.Boolean, VariableScope.Global, () => false);
        vm.Start("main.lsb"); vm.Update(0); Assert.Empty(vm.Diagnostics.Errors); Assert.Equal(7, Eval(vm, "v").AsInt()); Assert.True(Eval(vm, "flag").AsBool()); Assert.Equal(VmState.Completed, vm.State);
    }
    [Fact]
    public void ExtractFilePassesListOverwriteAndDestinationToHost()
    { var host = new RecordingSystem(); using var vm = NewVm(system: host); Assert.True(Eval(vm, "ExtractFile(b,FALSE,\"out\")").AsBool()); Assert.Equal("extract:first|second:False:out", host.Last); }
    [Fact]
    public void FixStrRemovesOnlyAnIncompleteTrailingDoubleByteLead()
    { using var vm = NewVm(); Assert.Equal("あ", Eval(vm, "FixStr(Copy(\"あいう\",1,3))").AsString()); Assert.Equal("あい", Eval(vm, "FixStr(\"あい\")").AsString()); }
    [Fact]
    public void GetSelectedAcceptsIndexOrNameAndReportsMissingItemsFalse()
    { using var vm = NewVm(); Eval(vm, "SetSelected(\"menu\",1,TRUE)"); Assert.True(Eval(vm, "GetSelected(\"menu\",\"second\")").AsBool()); Assert.False(Eval(vm, "GetSelected(\"menu\",99)").AsBool()); }
    [Fact]
    public void IndexOfMenuReturnsZeroBasedExactMatchOrMinusOne()
    { using var vm = NewVm(); Assert.Equal(1, Eval(vm, "IndexOfMenu(\"menu\",\"second\")").AsInt()); Assert.Equal(-1, Eval(vm, "IndexOfMenu(\"menu\",\"SECOND\")").AsInt()); }
    [Fact]
    public void LengthCountsLegacyBytesRatherThanUnicodeCodeUnits()
    { using var vm = NewVm(); Assert.Equal(3, Eval(vm, "Length(\"あA\")").AsInt()); Assert.Equal(2, Eval(vm, "JLength(\"あA\")").AsInt()); }
    [Fact]
    public void OpenUrlForwardsWithoutOpeningAnythingInHeadlessMode()
    { var host = new RecordingSystem(); using var vm = NewVm(system: host); Eval(vm, "OpenUrl(\"https://example.invalid\")"); Assert.Equal("url:https://example.invalid", host.Last); Assert.False(new HeadlessSystemHost().OpenUrl("https://example.invalid")); }
    [Fact]
    public void OrdReturnsTheFirstLegacyByte()
    { using var vm = NewVm(); Assert.Equal(65, Eval(vm, "Ord(\"A\")").AsInt()); Assert.Equal(0x82, Eval(vm, "Ord(\"あ\")").AsInt()); }
    [Fact]
    public void SetCheckChangesOnlyTheNamedItem()
    { using var vm = NewVm(); Eval(vm, "SetCheck(\"menu\",1,TRUE)"); Assert.False(Eval(vm, "GetCheck(\"menu\",0)").AsBool()); Assert.True(Eval(vm, "GetCheck(\"menu\",1)").AsBool()); }
    [Fact]
    public void SetVisibleExcludesHiddenItemsFromAutomaticSelection()
    { using var vm = NewVm(); Eval(vm, "SetVisible(\"menu\",0,FALSE)"); Assert.False(Eval(vm, "GetVisible(\"menu\",0)").AsBool()); Assert.True(vm.SelectMenu("menu", 0)); Assert.Equal("second", Eval(vm, "@SelStr").AsString()); Assert.Equal(1, Eval(vm, "@SelIndex").AsInt()); }
    [Fact]
    public void SetWallPaperPreservesEmptySourceAndPlacementAtHostBoundary()
    { var host = new RecordingSystem(); using var vm = NewVm(system: host); Assert.True(Eval(vm, "SetWallPaper(\"\",2)").AsBool()); Assert.Equal("wall::2", host.Last); }
    [Fact]
    public void TrimRemovesAsciiWhitespaceButKeepsFullWidthSpace()
    { using var vm = NewVm(); Assert.Equal("　a　", Eval(vm, "Trim(\" 　a　\\n\")").AsString()); }
    [Fact]
    public void CallHistDisplaysRecordedTextWithoutReplayingEventsOrAdvancingHistory()
    {
        var text = new TpWord(); text.Glyphs.Add(new CharacterGlyph(Str("A")));
        using var vm = NewVm(out var scripts, Script(ExecutionTests.Text(text, true))); vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        int count = vm.HistoryCount;
        scripts.Add("history.lsb", Script(Command(CommandType.CallHist, ("Target", ExpressionParser.Parse("\"message\"")), ("Count", ExpressionParser.Parse("1")))));
        vm.Start("history.lsb"); vm.Update(2); Assert.Equal("A", vm.Scene.Find("message")!.TextPlayback!.VisibleText);
        Assert.True(vm.Scene.Find("message")!.TextPlayback!.DisplayOnly); Assert.Equal(count, vm.HistoryCount); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void CinemaCompletesOnVirtualTimeAndUnblocksPlayingWait()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render")); files.WriteAllBytes("mem:c.lcm", CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Box(), 6)).OriginalBytes.Span);
        using var vm = NewVm(Script(CinemaIntegrationTests.New(CommandType.Cinema, "c", "mem:c.lcm"), Wait("GetProp(\"c\",PR_PLAYING)", 0), Calc("v=7")));
        vm.Files = files; vm.Start("main.lsb"); vm.Update(0); Assert.Equal(VmState.Waiting, vm.State); vm.Update(100); Assert.Equal(7, Eval(vm, "v").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void ContinueSkipsTheRemainderAndRunsTheLoopIncrement()
    {
        using var vm = NewVm(Script(Command(CommandType.While, ("Calc", ExpressionParser.Parse("v<3")), ("End", uint.MaxValue)),
            Command(CommandType.Continue, ("Calc", ExpressionParser.Parse("TRUE")), ("Start", 3u)), Calc("v=99"),
            Command(CommandType.WhileLoop, ("Calc", ExpressionParser.Parse("v=v+1")), ("Start", 0u))));
        vm.Start("main.lsb"); vm.Update(0); Assert.Equal(3, Eval(vm, "v").AsInt()); Assert.Equal(VmState.Completed, vm.State);
    }
    [Fact]
    public void GameSaveCapturesTheContinuationAfterTheInstruction()
    {
        using var vm = NewVm(Script(Calc("v=7"), Command(CommandType.GameSave, ("No", ExpressionParser.Parse("2")), ("Caption", ExpressionParser.Parse("\"slot\"")), ("Page", Str(""))), Wait("TRUE", 100)));
        vm.Start("main.lsb"); vm.Update(0); Assert.Equal("slot", vm.GetSaveCaption(2)); Eval(vm, "v=9"); Assert.True(vm.LoadGame(2)); Assert.Equal(7, Eval(vm, "v").AsInt()); vm.Update(1); Assert.Equal(VmState.Waiting, vm.State);
    }
    [Fact]
    public void GameLoadReplacesVariablesAndResumesSavedScript()
    {
        using var vm = NewVm(out var scripts, Script(Wait("TRUE", 100)));
        scripts.Add("load.lsb", Script(Calc("v=9"), Command(CommandType.GameLoad, ("No", ExpressionParser.Parse("2")))));
        vm.Start("main.lsb"); vm.Update(0); Eval(vm, "v=7"); vm.SaveGame(2, "slot"); vm.Start("load.lsb"); vm.Update(1);
        Assert.Equal(7, Eval(vm, "v").AsInt()); Assert.Equal("main.lsb", vm.GetExecutionStack()[0].Script); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void MenuCloseNotifiesClosingThenClosedAndDeletesTheMenu()
    {
        using var vm = NewVm(out var scripts, Script(Command(CommandType.MenuClose, ("Target", ExpressionParser.Parse("\"menu\""))), Wait("TRUE", 100)));
        scripts.Add("closing.lsb", Script(Calc("s=s++\"a\""))); scripts.Add("closed.lsb", Script(Calc("s=s++\"b\"")));
        vm.SetProperty("menu", PropertyType.PR_ONCLOSING, "closing.lsb"); vm.SetProperty("menu", PropertyType.PR_ONCLOSED, "closed.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.Update(2); Assert.Null(vm.Scene.Find("menu")); Assert.Equal("ab", Eval(vm, "s").AsString()); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void MovieWithNoVideoFileDoesNotBlockTheScript()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        using var vm = NewVm(Script(CinemaIntegrationTests.New(CommandType.Movie, "video", "absent.avi"), Wait("GetProp(\"video\",PR_PLAYING)", 0), Calc("v=7")));
        vm.Files = files; vm.Start("main.lsb"); vm.Update(0); Assert.Equal(7, Eval(vm, "v").AsInt()); Assert.False(vm.GetProperty("video", PropertyType.PR_PLAYING).AsBool()); Assert.Empty(vm.Diagnostics.Errors);
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Kind == "cmd");
    }
    [Fact]
    public void ScrollbarNewCreatesAClampedControllableRange()
    {
        using var vm = NewVm(Script(CinemaIntegrationTests.New(CommandType.ScrollbarNew, "scroll", "", (PropertyType.PR_MIN, "2"), (PropertyType.PR_MAX, "8"), (PropertyType.PR_VALUE, "20"))));
        vm.Start("main.lsb"); vm.Update(0); Assert.Equal(SceneObjectKind.Scrollbar, vm.Scene.Find("scroll")!.Kind); Assert.Equal(8, vm.GetProperty("scroll", PropertyType.PR_VALUE).AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }

    private static LmVm NewVm(LsbScript? main = null, ISystemHost? system = null) => NewVm(out _, main, system);
    private static LmVm NewVm(out MemoryScriptSource scripts, LsbScript? main = null, ISystemHost? system = null)
    {
        scripts = new MemoryScriptSource(); scripts.Add("main.lsb", main ?? Script()); scripts.Add("end.lsb", Script());
        var vm = new LmVm(scripts, new() { CollectCoverage = true, InstantText = true }, system: system);
        foreach (string name in new[] { "v", "w", "bp", "hz" }) vm.Expressions.Variables.Declare(name, OperandType.Integer, VariableScope.Global, () => 0);
        vm.Expressions.Variables.Declare("s", OperandType.String, VariableScope.Global, () => ""); vm.Expressions.Variables.Declare("flag", OperandType.Boolean, VariableScope.Global, () => false);
        foreach (string name in new[] { "a", "b" }) vm.Expressions.Variables.Declare(name, OperandType.String, VariableScope.Global, () => "").Replace(new[] { LmValue.From("first"), LmValue.From("second") });
        vm.Scene.Create("message", SceneObjectKind.Message); vm.Scene.Create("menu", SceneObjectKind.Menu); vm.SetProperty("menu", PropertyType.PR_TEXT, "first\r\nsecond");
        return vm;
    }
    private static LmValue Eval(LmVm vm, string expression) => vm.Expressions.Evaluator.Evaluate(expression);
    private sealed class RecordingSystem : ISystemHost
    {
        public string Last { get; private set; } = "";
        public IReadOnlyList<DisplayMode> DisplayModes => [];
        public string GetSaveCaption(int slot) => "";
        public bool OpenUrl(string url) { Last = "url:" + url; return true; }
        public bool SetWallPaper(string source, int placement) { Last = $"wall:{source}:{placement}"; return true; }
        public bool ExtractFile(IReadOnlyList<string> sources, bool confirmOverwrite, string destination) { Last = $"extract:{string.Join('|', sources)}:{confirmOverwrite}:{destination}"; return true; }
        public bool CopyFile(GameFileSystem files, string source, string destination) => false;
    }
}
