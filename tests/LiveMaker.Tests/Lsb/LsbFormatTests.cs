using System.Text;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Tests.TestSupport;
using LiveMaker.Core.Text;

namespace LiveMaker.Tests.Lsb;

public sealed class LsbFormatTests
{
    internal static Encoding Encoding { get; } = new LmEncoding().GameEncoding;

    [Fact]
    public void AllSyntheticScriptsParseAndRoundTrip()
    {
        var files = Directory.GetFiles(TestResources.FixturesDirectory, "*.lsb", SearchOption.AllDirectories)
            .Where(f => !string.Equals(Path.GetFileName(Path.GetDirectoryName(f)), "lsb", StringComparison.Ordinal)).ToArray();
        Assert.Equal(35, files.Length);
        foreach (var file in files) AssertRoundTrip(file);
    }

    [Fact]
    public void AllSampleScriptsRoundTripByteForByte()
    {
        var files = Directory.GetFiles(TestResources.SampleExtractDirectory, "*.lsb", SearchOption.AllDirectories);
        Assert.Equal(261, files.Length);
        var commands = 0;
        var parameterTypes = new Dictionary<byte, int>();
        foreach (var file in files)
        {
            var script = AssertRoundTrip(file);
            Assert.Equal(117U, script.Version);
            parameterTypes[script.ParamType] = parameterTypes.GetValueOrDefault(script.ParamType) + 1;
            commands += script.Commands.Count;
        }
        Assert.Equal(93944, commands);
        Assert.Equal(258, parameterTypes[1]); Assert.Equal(2, parameterTypes[3]); Assert.Equal(1, parameterTypes[4]);
    }

    [Fact]
    public void LoadedParameterTypeBytesArePreservedEvenWhenNotACompiledPageType()
    {
        var bytes = File.ReadAllBytes(TestResources.FixturePath("lsb", "all-commands-v117.lsb"));
        foreach (byte type in new byte[] { 0, 1, 2, 3, 4, 0x81 })
        {
            bytes[4] = type;
            var script = LsbScript.Read(bytes, Encoding);
            Assert.Equal(type, script.ParamType); Assert.Equal(bytes, script.Write());
        }
    }

    private static LsbScript AssertRoundTrip(string file)
    {
        var bytes = File.ReadAllBytes(file);
        LsbScript script;
        try { script = LsbScript.Read(bytes, Encoding); }
        catch (InvalidDataException ex) { throw new InvalidDataException($"{file}: {ex.Message}", ex); }
        Assert.True(bytes.AsSpan().SequenceEqual(script.Write()), $"Round-trip mismatch: {file}");
        return script;
    }

    [Fact]
    public void SampleProjectSettings()
    {
        var project = LpbProject.Read(File.ReadAllBytes(Path.Combine(TestResources.SampleExtractDirectory, "live.lpb")), Encoding);
        Assert.Equal(117U, project.Version);
        Assert.Equal((800, 600), (project.Width, project.Height));
        Assert.NotEmpty(project.InitialScript.Text);
        Assert.NotEmpty(project.SystemSettings);
    }

    [Fact]
    public void OfficialProjectSettings()
    {
        var files = Directory.GetFiles(TestResources.OfficialDirectory, "*.lpb", SearchOption.AllDirectories);
        Assert.Single(files);
        var project = LpbProject.Read(File.ReadAllBytes(files[0]), Encoding);
        Assert.Equal((640, 480), (project.Width, project.Height));
        Assert.NotEmpty(project.InitialScript.Text);
    }

    [Fact]
    public void StringsRetainNonCanonicalCp932BytesAndPermitEditing()
    {
        var text = LsbString.FromBytes([0x87, 0x90], Encoding);
        Assert.Equal("≒", text.Text);
        Assert.Equal(new byte[] { 0x87, 0x90 }, text.GetBytes());
        Assert.NotEqual(text.GetBytes(), Encoding.GetBytes(text.Text));
        text.Text = "A";
        Assert.False(text.IsUnmodified);
        Assert.Equal(new byte[] { 65 }, text.GetBytes());
        text.Text = "≒";
        Assert.True(text.IsUnmodified);
        Assert.Equal(new byte[] { 0x87, 0x90 }, text.GetBytes());
    }

    [Fact]
    public void DuplicateMappingCompatibilityStillRejectsUndefinedAndTruncatedCp932()
    {
        Assert.Throws<DecoderFallbackException>(() => LsbString.FromBytes([0x81], Encoding));
        Assert.Throws<DecoderFallbackException>(() => LsbString.FromBytes([0x81, 0x30], Encoding));
        Assert.Throws<DecoderFallbackException>(() => LsbString.FromBytes([0x81, 0xad], Encoding));
        Assert.Throws<DecoderFallbackException>(() => LsbString.FromBytes([0x87, 0x90, 0x81], Encoding));
        var mixed = LsbString.FromBytes([0x3f, 0x87, 0x90, 0x83, 0x5c], Encoding);
        Assert.Equal("?≒ソ", mixed.Text);
        Assert.Equal(new byte[] { 0x3f, 0x87, 0x90, 0x83, 0x5c }, mixed.GetBytes());
        mixed.Text = "汉";
        Assert.Throws<EncoderFallbackException>(() => mixed.GetBytes());
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    [InlineData(-123.25)]
    [InlineData(double.Epsilon)]
    [InlineData(double.MaxValue)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ExtendedPreservesDoubleValues(double value)
    {
        Assert.Equal(BitConverter.DoubleToUInt64Bits(value), BitConverter.DoubleToUInt64Bits(Extended80.FromDouble(value).Value));
    }

    [Fact]
    public void ExtendedSpecialValuesRetainRawPayloads()
    {
        Assert.Equal(1UL << 63, BitConverter.DoubleToUInt64Bits(Extended80.FromDouble(-0.0).Value));
        byte[] raw = [1, 2, 3, 4, 5, 6, 7, 0xc0, 0xff, 0x7f];
        var value = new Extended80(raw);
        Assert.True(double.IsNaN(value.Value));
        Assert.Equal(raw, value.RawBytes.ToArray());
        Assert.Equal(1.0, new Extended80([0, 0, 0, 0, 0, 0, 0, 0x80, 0xff, 0x3f]).Value);
    }

    [Fact]
    public void RejectsTruncationAndUnsupportedVersions()
    {
        var data = File.ReadAllBytes(TestResources.FixturePath("evt", "終了待ち.lsb"));
        Assert.Throws<InvalidDataException>(() => LsbScript.Read(data.AsMemory(0, data.Length - 1), Encoding));
        data[0] = 118;
        Assert.Throws<InvalidDataException>(() => LsbScript.Read(data, Encoding));
    }

    [Theory]
    [InlineData(103)]
    [InlineData(104)]
    [InlineData(105)]
    [InlineData(106)]
    [InlineData(107)]
    [InlineData(108)]
    [InlineData(109)]
    [InlineData(110)]
    [InlineData(111)]
    [InlineData(112)]
    [InlineData(113)]
    [InlineData(114)]
    [InlineData(115)]
    [InlineData(116)]
    [InlineData(117)]
    public void All64CommandLayoutsMatchReferenceForEachVersion(int version)
    {
        var script = AssertRoundTrip(TestResources.FixturePath("lsb", $"all-commands-v{version}.lsb"));
        Assert.Equal(64, script.Commands.Count);
        Assert.Equal(Enum.GetValues<CommandType>(), script.Commands.Select(c => c.Type));
        var flip = script.Commands.Single(c => c.Type == CommandType.Flip);
        Assert.Equal(version >= 107, flip.Arguments.ContainsKey("StopEvent"));
        Assert.Equal(version == 117, flip.Arguments.ContainsKey("DifferenceOnly"));
        Assert.Equal(version >= 105, script.Commands.Single(c => c.Type == CommandType.GameSave).Arguments.ContainsKey("Label"));
        var image = script.Commands.Single(c => c.Type == CommandType.ImgNew);
        Assert.Equal(PropertyType.PR_NAME, Assert.Single(image.Components).Property);
        var stringOperand = Assert.IsType<Operand.String>(image.Components[0].Expression.Operations[0].Operands[0]);
        Assert.Equal(@"literal\n", stringOperand.Value.Text);
        Assert.Equal(CalcFunction.IntToStr, image.Components[0].Expression.Operations[1].Function);
    }

    [Fact]
    public void ModifiedModelIsActuallySerialized()
    {
        var bytes = File.ReadAllBytes(TestResources.FixturePath("lsb", "all-commands-v117.lsb"));
        var script = LsbScript.Read(bytes, Encoding);
        script.Commands[3].Get<LsbString>("Name").Text = "edited label";
        var expression = script.Commands[14].Get<LiveParser>("Calc");
        expression.Operations[0].Operands.Clear();
        expression.Operations[0].Operands.Add(new Operand.Float(Extended80.FromDouble(-0.125)));
        expression.Operations[1].Operands.Add(new Operand.Boolean(255));
        var result = LsbScript.Read(script.Write(), Encoding);
        Assert.Equal("edited label", result.Commands[3].Get<LsbString>("Name").Text);
        var operations = result.Commands[14].Get<LiveParser>("Calc").Operations;
        Assert.Equal(-0.125, Assert.IsType<Operand.Float>(operations[0].Operands[0]).Value.Value);
        Assert.Equal((byte)255, Assert.IsType<Operand.Boolean>(operations[1].Operands[1]).RawValue);
    }
}
