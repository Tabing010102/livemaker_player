using System.Globalization;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Lsb;

public sealed class SurveyTests
{
    [Fact]
    public void SurveyFindsLiteralCalcSourcesAndSymbolicTextProperties()
    {
        LsbString S(string text) => LsbString.FromText(text, LsbFormatTests.Encoding);
        LiveParser Constant(Operand operand)
        {
            var expression = new LiveParser();
            var operation = new ParserOperation { Operator = OperatorType.Assign, Result = S("____arg") };
            operation.Operands.Add(operand);
            expression.Operations.Add(operation);
            return expression;
        }
        var script = new LsbScript();
        var expression = Constant(new Operand.String(S("DBDirectGetStr(\"names\",\"画像\",\"hero.gal\") ++ \"Ignored()\"")));
        var call = new ParserOperation { Operator = OperatorType.Function, Function = CalcFunction.Calc, Result = S("____calc") };
        call.Operands.Add(new Operand.Variable(S("____arg")));
        expression.Operations.Add(call);
        var propertyCall = new ParserOperation { Operator = OperatorType.Function, Function = CalcFunction.SetProp, Result = S("____prop") };
        propertyCall.Operands.AddRange([new Operand.String(S("message")), new Operand.Variable(S("PR_TEXT")), new Operand.String(S("menu"))]);
        expression.Operations.Add(propertyCall);
        var command = new LsbCommand { Type = CommandType.Calc };
        command.Arguments.Add("Calc", expression);
        script.Commands.Add(command);
        var set = new LsbCommand { Type = CommandType.SetProp };
        set.Arguments.Add("ObjName", Constant(new Operand.String(S("message"))));
        set.Arguments.Add("ObjProp", Constant(new Operand.Variable(S("PR_TEXT"))));
        set.Arguments.Add("Value", Constant(new Operand.Variable(S("dynamicText"))));
        script.Commands.Add(set);
        var bytes = script.Write();
        var report = GameSurvey.Run(new MemorySource(bytes), LsbFormatTests.Encoding);
        AssertCounts(report.SourceFunctions, "DBDirectGetStr=1");
        AssertCounts(report.CompiledFunctions, "Calc=1 SetProp=1");
        Assert.Equal(2, report.TextPropertyKinds.Count);
        Assert.Equal(1, report.TextPropertyKinds["function constant"]);
        Assert.Equal(1, report.TextPropertyKinds["SetProp expression"]);
        Assert.Equal(0, report.DynamicCalcCalls);
        Assert.Equal(bytes.Length + 3, report.UncompressedBytes);
    }

    [Theory]
    [InlineData("extract")]
    [InlineData("exe")]
    [InlineData("directory")]
    public void SampleSurveyMatchesEveryPlannedCommandFunctionAndTextCount(string sourceKind)
    {
        var path = sourceKind switch
        {
            "extract" => TestResources.SampleExtractDirectory,
            "exe" => Path.Combine(TestResources.SampleGameDirectory, "Game.exe"),
            _ => TestResources.SampleGameDirectory
        };
        using var source = GameSurveyFileSource.Open(path, LsbFormatTests.Encoding);
        var report = GameSurvey.Run(source, LsbFormatTests.Encoding);
        Assert.Equal(2875, report.Files);
        if (sourceKind == "extract")
        {
            Assert.Null(report.Archive);
            Assert.Empty(report.StorageMethods);
        }
        else
        {
            Assert.NotNull(report.Archive);
            Assert.Equal(102U, report.Archive.Version);
            Assert.Equal(2875, report.Archive.Entries);
            Assert.Equal(2875, report.Archive.ScrambledEntries);
            Assert.Equal(349000135, report.Archive.StoredBytes);
            Assert.Equal(348977135, report.Archive.PayloadBytes);
            Assert.Equal(1977856, report.Archive.ArchiveOffset);
            Assert.Equal(188965, report.Archive.DirectoryBytes);
            Assert.Equal("Executable", report.Archive.SourceKind);
            AssertCounts(report.StorageMethods, "Encrypted=2484 EncryptedZlib=391");
            AssertCounts(report.Archive.EncryptionFlags, "0=2873 1=2");
        }
        Assert.Equal(363905531, report.UncompressedBytes);
        AssertCounts(report.FileTypes, ".lsb=261 .gal=2319 .jpg=24 .mid=46 .ogg=175 .lpm=27 .lcm=12 .lmt=2 .txt=6 .cur=1 .lpb=1 .dat=1");
        Assert.Equal(261, report.Scripts);
        Assert.Equal(15391878, report.ScriptBytes);
        AssertCounts(report.ScriptVersions, "117=261");
        Assert.Equal(93944, report.Commands);
        AssertCounts(report.CommandCounts, """
            Calc=31568 Jump=12786 Wait=10084 Label=9780 Call=6939 If=6315 TextIns=3252 VarNew=2847 VarDel=2011 SetProp=1943
            Else=1539 Elseif=1169 ObjDel=873 ImgNew=736 Exit=573 WhileInit=322 While=322 WhileLoop=322 GetProp=58 BoxNew=50
            Sound=50 Flip=38 TileNew=36 PCReset=28 PropMotion=26 MesNew=25 Menu=22 MovieStop=21 LoadCabinet=21 Caption=20
            Button=19 Timer=18 Break=14 GaugeNew=12 Cinema=12 SliderNew=12 CallHist=10 SaveCabinet=9 PrevMenuNew=9 MediaPlay=8
            CGCaption=7 ClrHist=7 FormatHist=7 TextClr=5 DoEvent=4 Continue=3 EditNew=3 GameSave=2 GameLoad=2 Terminate=2
            ScrollbarNew=1 Movie=1 MenuClose=1
            """);
        AssertCounts(report.CompiledFunctions, """
            GetProp=2004 AddDelimiter=1866 Not=1440 AddArray=1352 SetProp=1133 ArrayToString=732 Random=564 VarExists=468
            Max=433 StringToArray=398 TrimArray=355 SetArray=328 Min=186 Exists=165 JPos=116 JCopy=78 GetArraySize=67
            StringReplace=53 ExtractFileName=43 Length=39 ChangeFileExt=38 Int=35 Copy=33 IntToStr=27 IndexOfStr=26
            IsDelimiter=25 JLength=23 SetCheck=22 InPrimary=20 ExtractFileExt=20 Pos=19 ListCompo=18 StrToIntDef=12
            UpperCase=12 SetEnabled=12 SaveScreen=8 Float=8 GetHistoryCount=8 IndexOfMenu=7 GetSelected=7 GetDisplayMode=6
            FileExists=6 SetHistoryMaxCount=6 Delete=5 Calc=5 ToScreenY=5 Ord=4 JDelete=4 FillMem=4 JInsert=3 InCabinet=3
            CopyArray=3 SetSelected=3 CreateObject=2 Abs=2 LoadTextFile=2 CompareText=2 Trim=2 CopyFile=2 DBGetTableCount=2
            DBGetTable=2 DBDeleteTable=2 GetSaveCaption=2 FixStr=2 AssignTemp=2 GetGroupIndex=2 ToScreenX=2 ExtractFile=1
            DBCreateTable=1 DBLoadTsvFile=1 StringOfChar=1 Chr=1 DeleteStack=1 SetVisible=1 GetVisible=1 GetEnabled=1
            DeleteArray=1 SetWallPaper=1 OpenUrl=1 GetItem=1 CopyMem=1
            """);
        AssertCounts(report.SourceFunctions, "DBDirectGetStr=6500");
        Assert.Empty(report.ExpressionErrors);
        Assert.Equal(3252, report.TextIns);
        Assert.Equal(2541, report.TextInsWithCharacters);
        Assert.Equal(135, report.ScriptsWithText);
        Assert.Equal(1, report.TextInsWithoutEventsVariablesImages);
        AssertCounts(report.TpWordVersions, "102=3252");
        AssertCounts(report.GlyphCounts, "Character=292669 Event=30706 Variable=1170 HistChar=6500 Image=280 Return=18215 Div=4");
        Assert.Equal(7670, report.VariableGlyphs);
        AssertCounts(report.BreakCounts, "Page=9782 Line=8433");
        Assert.Equal((2541, 9427L, 8, 111), (report.PageBreaksPerTextIns.Count, report.PageBreaksPerTextIns.Total, report.PageBreaksPerTextIns.P90, report.PageBreaksPerTextIns.Maximum));
        Assert.Equal(9279, report.TextPageSegments);
        Assert.Equal(8753, report.PagesWithoutPlaceholders);
        Assert.Equal(6461, report.PagesWithNames);
        Assert.Equal(1, report.PagesWithMultipleNames);
        Assert.Equal(84, report.PagesWithMultipleDecorators);
        Assert.Equal(23, report.PagesWithRuby);
        Assert.Equal(29, report.RubyDecorators);
        Assert.Equal((9279, 292669L, 60, 791), (report.CharactersPerPage.Count, report.CharactersPerPage.Total, report.CharactersPerPage.P90, report.CharactersPerPage.Maximum));
        Assert.Equal(80, report.NameKeys.Count);
        Assert.Equal(80, report.FoundNameKeys);
        Assert.Equal(91, report.NameTableRows);
        Assert.Equal(91, report.NameTableRowsWithLiteralNewline);
        Assert.Equal(91, report.NameImages);
        Assert.Empty(report.MissingNameKeys);
        Assert.Empty(report.NameTableImagesMissing);
        Assert.Equal(80, report.HistoryNameKeys.Count);
        Assert.Equal(26, report.HistoryNameKeysWithBackslash);
        Assert.Equal(372, report.HistoryNameReferencesWithBackslash);
        AssertCounts(report.NameCrossChecks, "Match=6462");
        Assert.Equal(18987, report.PrefixedEvents.Values.Sum());
        AssertCounts(report.PrefixedEvents, """
            CHANGECG=5830 =3248 CREATECG=2908 PLAYSND=1844 NAMELABEL=1680 DELETECG=888 MESON=750 STOPSND=545 QUAKE=447
            WAIT=394 PAUSE=337 MESOFF=57 MOTION=28 CGCHARCHG=17 RESUMEMEDIA=9 CGCHARNEW=5
            """);
        Assert.Equal(11719, report.UnprefixedEvents.Values.Sum());
        AssertCounts(report.UnprefixedEvents, "NAMELABEL=6500 MESEND=3248 CREATECG=1211 NOREPAGE=426 TEXTCLEAR=219 MENUENABLED=107 LOCK=6 MOTION=2");
        AssertCounts(report.GraphicsSources, "CHANGECG:.gal=5749 CREATECG:.gal=3224 CREATECG:color=580 CREATECG:.lmt=294 CHANGECG:color=81 CREATECG:.lcm=21");
        Assert.Equal(2499, report.FirstCharacterPrefixes["NAMELABEL, HistChar"]);
        Assert.Equal(1250, report.FirstCharacterPrefixes["CHANGECG(END), NAMELABEL, HistChar"]);
        Assert.Equal(755, report.FirstCharacterPrefixes["(none)"]);
        Assert.Equal(615, report.FirstCharacterPrefixes["NAMELABEL(END)"]);
        Assert.Equal(482, report.FirstCharacterPrefixes["CREATECG(END), NAMELABEL, HistChar"]);
        Assert.Equal(10, report.FirstCharacterPrefixes["CREATECG, NAMELABEL, HistChar"]);
        AssertCounts(report.BetweenCharactersNonCharacters, "Line=8170 Variable=949 Image=278 CHANGECG=191 PLAYSND=39 CREATECG=35 QUAKE=25 WAIT=25 NAMELABEL=18 PAUSE=16 HistChar=13 MOTION=6 DELETECG=4");
        Assert.Equal(2822, report.EmptyBatchBoundaryTails["MESEND"]);
        Assert.Equal(426, report.EmptyBatchBoundaryTails["NOREPAGE, MESEND"]);
        Assert.Equal(41, report.CompiledEventHandlers["ノベルシステム/メッセージボックス/イベント.lsb"].Count);
        // Full enumeration corrects the plan's assumption that all 12 LCMs are v112.
        AssertCounts(report.MediaSignatures, "GaleX200=2231 Gale106=62 Gale105=26 LiveCinema112=11 LiveCinema108=1 LiveMotion111=2");
    }

    [Fact]
    public void OfficialTemplateHasAll42DocumentedEventNames()
    {
        _ = LsbFormatTests.Encoding;
        var handlers = EventHandlerSurvey.ReadOfficial(new DirectorySurveyFileSource(TestResources.OfficialDirectory));
        var names = Assert.Single(handlers).Value;
        Assert.Equal(42, names.Count);
        var expected = "PAUSE SELECT MENU NOREPAGE TEXTPAUSE ANIMEON ANIMEOFF CHANGECG CREATECG DELETECG CGBASEDIR NAMELABEL FACE MESON MESOFF WAIT WAITPLAY PLAYSND STOPSND PAUSEMEDIA RESUMEMEDIA CHGVOL MENUENABLED MENUDISABLED CLEARHIST PLAYMOVIE STOPMOVIE LOCK UNLOCK INPTEXT SETWALL OPENURL TEXTCLEAR QUAKE QUAKESTOP SAVELOADENABLE SAVELOADDISABLE CGCHARNEW CGCHARCHG MESEND MOTION REPLAYSND";
        Assert.Equal(expected.Split(' ').Order(StringComparer.Ordinal), names);
    }

    private static void AssertCounts(Dictionary<string, long> actual, string expected)
    {
        var pairs = expected.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(token => token.Split('='))
            .ToDictionary(parts => parts[0], parts => long.Parse(parts[1], CultureInfo.InvariantCulture), StringComparer.Ordinal);
        Assert.Equal(pairs.OrderBy(p => p.Key, StringComparer.Ordinal), actual.OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    private sealed class MemorySource(byte[] bytes) : ISurveyFileSource
    {
        public IReadOnlyList<SurveyFile> Files { get; } = [new("synthetic.lsb", null), new("sound.ogg", null)];
        public SurveyArchiveInfo? ArchiveInfo => null;
        public Stream OpenRead(string name) => new MemoryStream(name == "synthetic.lsb" ? bytes : [1, 2, 3], writable: false);
    }
}
