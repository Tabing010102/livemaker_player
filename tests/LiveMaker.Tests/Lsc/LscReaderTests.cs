using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lns;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Lsc;

public sealed class LscReaderTests
{
    internal static byte[] Xml(string commands) => Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><Page><Version>200</Version><Command>" + commands + "</Command></Page>");

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void XmlPreservesDeclaredPageParameterType(int paramType)
    {
        var source = Encoding.UTF8.GetBytes($"<Page><Version>200</Version><ParamType>{paramType}</ParamType><CallName/><NovelParam/><Command><Item Command=\"Terminate\"/></Command></Page>");
        var script = LscReader.Read(source);
        Assert.Equal((byte)paramType, script.ParamType);
        Assert.Equal((byte)paramType, script.Write(LsbFileFormat.Legacy)[4]);
        Assert.Equal((byte)paramType, LsbScript.Read(script.Write(), LmEncoding.Cp932).ParamType);
    }

    [Fact]
    public void NewAndMissingSourceParameterTypesDefaultToNativeInteger()
    {
        Assert.Equal(1, new LsbScript().ParamType);
        Assert.Equal(1, LscReader.Read(Xml("<Item Command=\"Terminate\"/>")).ParamType);
        Assert.Equal(1, LscReader.Read(Encoding.ASCII.GetBytes("LiveMakerB101\r\n\r\n0\r\n0\r\n\r\n")).ParamType);
        Assert.Throws<InvalidDataException>(() => LscReader.Read(Encoding.ASCII.GetBytes("<Page><Version>200</Version><ParamType>256</ParamType><Command/></Page>")));
    }

    [Theory]
    [InlineData(101)]
    [InlineData(102)]
    [InlineData(103)]
    [InlineData(104)]
    public void TextHeaderParameterTypeIsSeparateFromCallNameAndFlags(int version)
    {
        foreach (byte type in new byte[] { 1, 2, 3, 4 })
        {
            var lines = new List<string> { $"LiveMakerB{version}", type.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            if (version == 104) lines.Add("call-name");
            lines.AddRange(["0", "0", ""]);
            lines.Add(Convert.ToHexString(Encoding.ASCII.GetBytes("Calc\t0\t0\t1\t0\t1").Select(b => (byte)(b ^ 0x77)).ToArray()));
            var script = LscReader.Read(Encoding.ASCII.GetBytes(string.Join("\r\n", lines)));
            Assert.Equal(type, script.ParamType);
            Assert.Equal(CommandType.Calc, Assert.Single(script.Commands).Type);
            Assert.Equal(type, script.Write(LsbFileFormat.Legacy)[4]);
        }
    }

    [Fact]
    public void XmlDeclarationConstantsAliasesAndSeparatedArraysAreCompiled()
    {
        var project = LprProject.Read(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("[Const]\nName0=色\nValue0=$123456\n")).ToArray());
        var script = LscReader.Read(Xml("""
            <Item Command="ImgNew"><Name>"中文"</Name><PR_COLOR>色</PR_COLOR><PR_PARAM1>7</PR_PARAM1><PR_PADDINGRIGHT>3</PR_PADDINGRIGHT></Item>
            <Item Command="Call"><Page>other.lsc:entry</Page><Params>"first"&#2;2 + 3</Params><Calc>TRUE</Calc></Item>
            """), new LmEncoding(932), project);
        var evaluator = new ExpressionRuntime().Evaluator;
        Assert.Equal("中文", evaluator.Evaluate(script.Commands[0].Components[0].Expression).AsString());
        Assert.Equal(0x123456, evaluator.Evaluate(script.Commands[0].Components.Single(p => p.Property == PropertyType.PR_COLOR).Expression).AsInt());
        Assert.Contains(script.Commands[0].Components, p => p.Property == PropertyType.PR_PADDING_RIGHT);
        var args = script.Commands[1].Get<List<LiveParser>>("Params");
        Assert.Equal(2, args.Count); Assert.Equal(5, evaluator.Evaluate(args[1]).AsInt());
        Assert.Equal(script.Write(), LsbScript.Read(script.Write(), LmEncoding.Cp932).Write());
    }

    [Fact]
    public void StructuredLoopsPatchBreakAndContinueAndPreserveSourceOrdinals()
    {
        var script = LscReader.Read(Xml("""
            <Item Command="VarNew" NotUpdate="1"><Name>i</Name><Type>1</Type></Item>
            <Item Command="VarNew" NotUpdate="1"><Name>sum</Name><Type>1</Type></Item>
            <Item Command="While" NotUpdate="1"><Init>i = 0</Init><Calc>i &lt; 5</Calc><Loop>i = i + 1</Loop></Item>
            <Item Command="Continue" Indent="1" NotUpdate="1"><Calc>i == 1</Calc></Item>
            <Item Command="Calc" Indent="1" NotUpdate="1"><Calc>sum = sum + i</Calc></Item>
            <Item Command="Break" Indent="1" NotUpdate="1"><Calc>i == 3</Calc></Item>
            <Item Command="Exit" NotUpdate="1"><Calc>TRUE</Calc></Item>
            """));
        var memory = new MemoryScriptSource(); memory.Add("main.lsc", script); var vm = new LmVm(memory); vm.Start("main.lsc");
        for (var now = 0; now < 20 && vm.State != VmState.Completed; now++) vm.Update(now);
        Assert.Empty(vm.Diagnostics.Errors); Assert.Equal(VmState.Completed, vm.State);
        Assert.Equal(5, vm.Expressions.Evaluator.Evaluate("sum").AsInt());
        Assert.Equal(2U, script.Commands.Single(c => c.Type == CommandType.While).LineNumber);
        var tail = script.Commands.Single(c => c.Type == CommandType.WhileLoop);
        Assert.Equal((uint)tail.Index, script.Commands.Single(c => c.Type == CommandType.Continue).Get<uint>("Start"));
    }

    [Fact]
    public void TextSourceUsesMaximumCommandIdAndXorBeforeCp932Decoding()
    {
        var lines = new[] { "LiveMakerB101", "1", "0", "0", "", "Calc\t0\t0\t1\t0\tx = \"ソ\\\\path\"" };
        lines[^1] = Convert.ToHexString(LmEncoding.Cp932.GetBytes(lines[^1]).Select(b => (byte)(b ^ 0x77)).ToArray());
        var script = LscReader.Read(LmEncoding.Cp932.GetBytes(string.Join("\r\n", lines)));
        var runtime = new ExpressionRuntime(); runtime.Variables.Declare("x", OperandType.String, VariableScope.Global, () => "");
        Assert.Equal("ソ\\path", runtime.Evaluator.Evaluate(Assert.Single(script.Commands).Get<LiveParser>("Calc")).AsString());
    }

    [Fact]
    public void OrdinaryEventTextUsesNative102LayoutWithoutEmptyModernTables()
    {
        var word = LnsCompiler.Compile("<EVENT VALUE=\"CREATECG\\n背景\\n色.gal\" END>");
        Assert.Equal(102, word.Version);
        var bytes = word.Write(false);
        // Header + decorator count + glyph count + event ID; the next field is the string length,
        // not a condition/link table or -1 condition index. This is what the sample reader consumes.
        Assert.Equal("TpWord102", Encoding.ASCII.GetString(bytes, 0, 9));
        Assert.Equal(0U, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(9)));
        Assert.Equal(1U, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(13)));
        Assert.Equal(6, bytes[17]);
        Assert.Equal("\u0001CREATECG\r\n背景\r\n色.gal", Encoding.UTF8.GetString(bytes, 22, bytes.Length - 22));
    }

    [Fact]
    public void ModernRichTextUsesValidDefaultTableReferencesAndPreservesConditions()
    {
        var word = LnsCompiler.Compile("A<IF TARGET=FALSE>B</IF><A HREF=OPEN>C</A><DIV PADLEFT=3>D</DIV>");
        Assert.Equal(105, word.Version);
        Assert.Equal("TRUE", word.Conditions[0].Target.Text);
        Assert.Equal("FALSE", word.Conditions[1].Target.Text);
        Assert.Equal("", word.Links[0].Event.Text);
        Assert.All(word.Glyphs, g => Assert.InRange(g.Condition, 0, word.Conditions.Count - 1));
        Assert.All(word.Glyphs.OfType<RealGlyph>(), g => Assert.InRange(g.Link, 0, word.Links.Count - 1));
        Assert.Equal(new[] { 0, 1, 0, 0 }, word.Glyphs.OfType<CharacterGlyph>().Select(g => g.Condition));
        Assert.Equal(new[] { 0, 0, 1, 0 }, word.Glyphs.OfType<RealGlyph>().Select(g => g.Link));
        Assert.Equal(word.Write(), TpWord.Read(word.Write(), Encoding.UTF8, true).Write());
    }

    [Fact]
    public void RichTextExpandsProjectMacrosAndPreservesEventsStylesAndEscapes()
    {
        var word = LnsCompiler.Compile("{E \"A B\" C}<B>字<RUBY VALUE=じ>中</RUBY></B><WAIT VALUE=0>文<CLEAR>\\<\\{<EVENT VALUE=\"\" END>",
            new Dictionary<string, string> { ["E"] = "<EVENT VALUE=\"TEST\\n%1\\n%2\\n%10\" END>" });
        var events = word.Glyphs.OfType<EventGlyph>().ToArray();
        Assert.True(events[0].EndBatch); Assert.Equal(new[] { "TEST", "A B", "C" }, events[0].Parameters);
        Assert.True(events[1].IsBatchBoundaryOnly);
        Assert.Contains(word.Glyphs, g => g is ReturnGlyph { Kind: TextBreak.Page });
        Assert.Equal("字中文<{", string.Concat(word.Glyphs.OfType<CharacterGlyph>().Select(c => c.Character.Text)));
        Assert.Contains(word.Decorators, d => d.Ruby.Text == "じ");
        Assert.Equal(0U, word.Glyphs.OfType<CharacterGlyph>().Single(c => c.Character.Text == "文").TextSpeed);
        Assert.Equal(word.Write(), TpWord.Read(word.Write(), Encoding.UTF8, true).Write());
        Assert.Throws<InvalidDataException>(() => LnsCompiler.Compile("{A}", new Dictionary<string, string> { ["A"] = "{A}" }));
        Assert.Throws<InvalidDataException>(() => LnsCompiler.Compile("{MISSING}"));
    }

    [Fact]
    public void ProjectSettingsUseActiveDefinitionsAndDetectConstantCycles()
    {
        var project = LprProject.Read(Encoding.UTF8.GetBytes("""
            [Setting]
            ScrSizeX=640
            ScrSizeY=480
            StartPage=main.lsc
            [Const]
            Name0=X
            Value0=2 + 3
            [ConstChange]
            Name0=X
            Value0=99
            [StatusVar]
            Name0=Status
            Type0=1
            Value0=X * 2
            """), new LmEncoding(65001));
        Assert.Equal(new Operand.Integer(10), Assert.Single(project.ToProject().SystemSettings).Value);
        Assert.Throws<InvalidDataException>(() => new LscExpressionCompiler(new Dictionary<string, string> { ["X"] = "Y", ["Y"] = "X" }).Compile("X"));
    }

    [Fact]
    public void NativeConcatenationBindsBelowArithmetic()
    {
        var evaluator = new ExpressionRuntime().Evaluator;
        Assert.Equal("name2", evaluator.Evaluate("\"name\" ++ 5 - 3").AsString());
        Assert.Equal("name8", evaluator.Evaluate("\"name\" ++ 2 + 3 * 2").AsString());
    }

    [Fact]
    public void NativeFontMarkupUsesConfirmedDecoratorSlots()
    {
        var word = LnsCompiler.Compile("<FONT COLOR=#123456 BCOLOR=#654321 SCOLOR=#010203 SIZE=28 NAME='Test Font' BORDER=2 SHADOW=3><B>字</B></FONT>");
        var style = Assert.Single(word.Decorators);
        Assert.Equal(0x563412U, style.Unknown2); Assert.Equal(0x214365U, style.Unknown3);
        Assert.Equal(28U, style.Unknown4); Assert.Equal(1, style.Unknown5); Assert.Equal(0, style.Unknown6);
        Assert.Equal(2U, style.Unknown7); Assert.Equal("Test Font", style.Unknown8.Text);
        Assert.Equal(3U, style.Unknown10); Assert.Equal(0x030201U, style.Unknown11);
        Assert.Throws<InvalidDataException>(() => LnsCompiler.Compile("<NOBR>unsupported</NOBR>"));
    }

    [Fact]
    public void MutedEditorDirectivesStillSelectNonemptyProjectConstants()
    {
        var project = LprProject.Read(Encoding.UTF8.GetBytes("[Const]\nName0=EMPTY\nValue0=\nName1=PAGE\nValue1=\"sub.lsc:entry\""), new LmEncoding(65001));
        var script = LscReader.Read(Xml("""
            <Item Command="IFDEF" Mute="1"><Const>EMPTY</Const></Item>
            <Item Command="Terminate"/>
            <Item Command="ENDIF" Mute="1"/>
            <Item Command="IFDEF" Mute="1"><Const>PAGE</Const></Item>
            <Item Command="Call"><Page>PAGE</Page></Item>
            <Item Command="ENDIF" Mute="1"/>
            """), project: project);
        Assert.Equal("sub.lsc:entry", Assert.Single(script.Commands).Get<LabelReference>("Page").Page.Text);
    }

    [Fact]
    public void VfsSourceFallbackKeepsBinaryPriorityAndRunsLprProject()
    {
        var directory = TestArtifacts.DirectoryFor("lsc-tests/" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "main.lsc"), Xml("<Item Command=\"Terminate\"/>"));
            File.WriteAllText(Path.Combine(directory, "live.lpr"), "[Setting]\nScrSizeX=320\nScrSizeY=240\nStartPage=main.lsc");
            using var files = GameFileSystem.Open(directory);
            Assert.EndsWith(".lsc", files.Resolve("MAIN.LSB")!.Path, StringComparison.OrdinalIgnoreCase);
            var vm = LmVm.FromGame(files); vm.Update(0); Assert.Equal(VmState.Terminated, vm.State); Assert.Equal(320, vm.Width);
            File.WriteAllBytes(Path.Combine(directory, "main.lsb"), LscReader.Read(Xml("<Item Command=\"Exit\"/>")).Write());
            Assert.EndsWith(".lsb", files.Resolve("main.lsc")!.Path, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(CommandType.Exit, Assert.Single(new VfsScriptSource(files, new()).Load("main.lsc").Commands).Type);
        }
        finally { Directory.Delete(directory, true); }
    }
}
