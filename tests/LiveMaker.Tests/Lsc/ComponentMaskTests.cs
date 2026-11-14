using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Lsc;

public sealed class ComponentMaskTests
{
    // Independent corpus counts (261 sample LSB headers / 42 official XML Param tables).
    public static TheoryData<CommandType, int> CanonicalRows => new()
    {
        { CommandType.BoxNew, 45 }, { CommandType.ImgNew, 54 }, { CommandType.MesNew, 56 }, { CommandType.Timer, 6 },
        { CommandType.Movie, 54 }, { CommandType.Cinema, 41 }, { CommandType.Caption, 53 }, { CommandType.Menu, 87 },
        { CommandType.Button, 58 }, { CommandType.ParticleNew, 46 }, { CommandType.FireNew, 41 }, { CommandType.Sound, 14 },
        { CommandType.EditNew, 20 }, { CommandType.MemoNew, 21 }, { CommandType.MapImgNew, 43 }, { CommandType.WaveNew, 38 },
        { CommandType.TileNew, 48 }, { CommandType.SliderNew, 47 }, { CommandType.ScrollbarNew, 48 }, { CommandType.GaugeNew, 42 },
        { CommandType.CGCaption, 41 }, { CommandType.PrevMenuNew, 31 }, { CommandType.SaveCabinet, 1 }, { CommandType.LoadCabinet, 1 }
    };

    [Theory]
    [MemberData(nameof(CanonicalRows))]
    public void SyntheticComponentsHaveFullRowsAndUnspecifiedPropertiesAreEmpty(CommandType type, int count)
    {
        var script = LscReader.Read(LscReaderTests.Xml($"<Item Command=\"{type}\"><Name>\"probe\"</Name></Item>"));
        var command = Assert.Single(script.Commands);
        Assert.Equal(count, command.Components.Count);
        Assert.Equal(count, script.ComponentProperties(type).Count());
        Assert.Equal("probe", new ExpressionRuntime().Evaluator.Evaluate(command.Components[0].Expression).AsString());
        Assert.All(command.Components.Skip(1), p => Assert.Empty(p.Expression.Operations));
        Assert.Equal(script.Write(), LsbScript.Read(script.Write(), LmEncoding.Cp932).Write());
        Assert.Equal(24, NativeComponentProperties.Commands.Count());
        // The editor emits unused header rows too; they must not disappear on a one-command page.
        Assert.Equal(87, script.ComponentProperties(CommandType.Menu).Count());
    }

    [Fact]
    public void SyntheticExtraPropertiesAreRetainedWithoutDroppingTheCanonicalRow()
    {
        var script = LscReader.Read(LscReaderTests.Xml("<Item Command=\"Menu\"><PR_WIDTH>600</PR_WIDTH><PR_HEIGHT>180</PR_HEIGHT></Item>"));
        Assert.Equal(89, script.ComponentProperties(CommandType.Menu).Count());
        var evaluator = new ExpressionRuntime().Evaluator;
        Assert.Equal(180, evaluator.Evaluate(script.Commands[0].Components.Single(c => c.Property == PropertyType.PR_HEIGHT).Expression).AsInt());
        Assert.Empty(script.Commands[0].Components.Single(c => c.Property == PropertyType.PR_VISIBLE).Expression.Operations);
    }

    [Fact]
    public void ExplicitXmlTableIsExactIncludingUnusedRowsAndMissingValues()
    {
        var script = LscReader.Read(Encoding.UTF8.GetBytes("""
            <Page><Version>200</Version><Param>
            <ImgNew><PR_NAME>1</PR_NAME><PR_DELAY>1</PR_DELAY><PR_SOURCE>0</PR_SOURCE></ImgNew>
            <BoxNew><PR_COLOR>1</PR_COLOR></BoxNew><Menu/>
            </Param><Command><Item Command="ImgNew"><Name>"probe"</Name><PR_SOURCE>INVALID(</PR_SOURCE></Item></Command></Page>
            """));
        Assert.Equal(new[] { PropertyType.PR_NAME, PropertyType.PR_DELAY }, script.ComponentProperties(CommandType.ImgNew));
        Assert.Empty(script.Commands[0].Components[1].Expression.Operations);
        Assert.Equal(new[] { PropertyType.PR_COLOR }, script.ComponentProperties(CommandType.BoxNew));
        Assert.Empty(script.ComponentProperties(CommandType.Menu));
        Assert.Empty(script.ComponentProperties(CommandType.Caption));
        // Empty LiveParser is exactly a u32 operation count of zero, not Assign(0) or Assign("").
        Assert.Equal(new byte[4], script.Write(LsbFileFormat.Legacy)[^4..]);
    }

    [Theory]
    [InlineData(101)] [InlineData(102)] [InlineData(103)] [InlineData(104)]
    public void TextTableRetainsEnabledSlotsMissingFromTheShortArgumentList(int version)
    {
        int last = (int)CommandType.ImgNew;
        var lines = new List<string> { $"LiveMakerB{version}", "1" };
        if (version == 104) lines.Add("");
        lines.AddRange(["0", last.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        for (int type = 0; type <= last; type++) lines.Add(type == last ? "0\t26" : "");
        static string Encode(string text) => Convert.ToHexString(Encoding.ASCII.GetBytes(text).Select(b => (byte)(b ^ 0x77)).ToArray());
        if (version == 104) lines[^1] = Encode(lines[^1]);
        lines.Add(Encode("ImgNew\t0\t0\t1\t0\t\"probe\""));
        var script = LscReader.Read(Encoding.ASCII.GetBytes(string.Join("\r\n", lines)));
        Assert.Equal(new[] { PropertyType.PR_NAME, PropertyType.PR_DELAY }, script.ComponentProperties(CommandType.ImgNew));
        Assert.Empty(script.Commands[0].Components[1].Expression.Operations);
        Assert.Empty(script.ComponentProperties(CommandType.Menu));
        Assert.Equal(new byte[4], script.Write(LsbFileFormat.Legacy)[^4..]);
    }

    [Fact]
    public void CanonicalRowsMatchSampleModesAndAllSampleScriptsStayByteIdentical()
    {
        using var archive = VfArchive.Open(Path.Combine(TestResources.SampleGameDirectory, "Game.exe"));
        var histograms = NativeComponentProperties.Commands.ToDictionary(t => t, _ => new Dictionary<string, int>());
        int pages = 0, emptyProperties = 0;
        foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)))
        {
            byte[] bytes = archive.Read(entry); var script = LsbScript.Read(bytes, LmEncoding.Cp932);
            Assert.Equal(bytes, script.Write()); pages++;
            foreach (var (type, counts) in histograms)
            {
                string row = string.Join(',', script.ComponentProperties(type).Select(p => (int)p));
                counts[row] = counts.GetValueOrDefault(row) + 1;
            }
            foreach (var command in script.Commands.Where(c => c.Components.Count > 0))
            {
                int offset = command.Offset + 11;
                foreach (var component in command.Components)
                {
                    var parser = component.Expression;
                    if (parser.Operations.Count == 0)
                    { Assert.Equal(new byte[4], bytes.AsSpan(offset, 4).ToArray()); emptyProperties++; }
                    // Independent size walk to check the actual source bytes, not a reserialized parser.
                    offset += 4;
                    foreach (var operation in parser.Operations)
                    {
                        offset += 9 + operation.Result.GetBytes().Length + (operation.Function is null ? 0 : 1);
                        foreach (var operand in operation.Operands) offset += 1 + (operand switch
                        {
                            Operand.Variable v => 4 + v.Name.GetBytes().Length,
                            Operand.String s => 4 + s.Value.GetBytes().Length,
                            Operand.Integer => 4, Operand.Boolean => 1, Operand.Float => 10,
                            _ => throw new InvalidDataException()
                        });
                    }
                }
            }
        }
        Assert.Equal(261, pages); Assert.True(emptyProperties > 1000);
        foreach (var (type, counts) in histograms)
            Assert.Equal(counts.MaxBy(pair => pair.Value).Key, string.Join(',', NativeComponentProperties.ForCommand(type).Select(p => (int)p)));
    }

    [Theory]
    [MemberData(nameof(CanonicalRows))]
    public void VmTreatsEveryEmptyPropertyLikeAnAbsentProperty(CommandType type, int _)
    {
        static LmVm Run(CommandType type, bool empty, bool named)
        {
            var script = LscReader.Read(LscReaderTests.Xml($"<Item Command=\"{type}\" NotUpdate=\"1\"/><Item Command=\"Wait\"><Calc>TRUE</Calc><Time>1000</Time></Item>"));
            var command = script.Commands[0]; command.Components.Clear();
            foreach (var property in Enum.GetValues<PropertyType>().Where(p => p != PropertyType.PR_NONE))
                if (property == PropertyType.PR_NAME && named) command.Components.Add(new(property, ExpressionParser.Parse("\"object\"")));
                else if (empty) command.Components.Add(new(property, new()));
            var source = new MemoryScriptSource(); source.Add("main.lsb", script);
            var vm = new LmVm(source); vm.Scene.Create("seed", SceneObjectKind.Box, SceneGraph.BackSurface);
            vm.Start("main.lsb"); vm.Update(0); vm.Update(16); return vm;
        }
        foreach (bool named in new[] { false, true })
        {
            using var absent = Run(type, false, named); using var empty = Run(type, true, named);
            Assert.Empty(absent.Diagnostics.Errors); Assert.Empty(empty.Diagnostics.Errors);
            Assert.Equal(absent.GetSaveFingerprint(), empty.GetSaveFingerprint());
            Assert.Equal(absent.Diagnostics.Unimplemented.Select(d => (d.Kind, d.Name)), empty.Diagnostics.Unimplemented.Select(d => (d.Kind, d.Name)));
            Assert.Null(empty.Scene.Find("0"));
        }
    }
}
