using System.Text;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Lsb;

public sealed class LsbFormatTests
{
    internal static Encoding Encoding { get; } = CreateEncoding();

    private static Encoding CreateEncoding()
    {
        System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return System.Text.Encoding.GetEncoding(932);
    }

    [Fact]
    public void AllSyntheticScriptsParseAndRoundTrip()
    {
        var files = Directory.GetFiles(TestResources.FixturesDirectory, "*.lsb", SearchOption.AllDirectories);
        Assert.Equal(35, files.Length);
        foreach (var file in files) AssertRoundTrip(file);
    }

    [Fact]
    public void AllSampleScriptsRoundTripByteForByte()
    {
        var files = Directory.GetFiles(TestResources.SampleExtractDirectory, "*.lsb", SearchOption.AllDirectories);
        Assert.Equal(261, files.Length);
        var commands = 0;
        foreach (var file in files)
        {
            var script = AssertRoundTrip(file);
            Assert.Equal(117U, script.Version);
            commands += script.Commands.Count;
        }
        Assert.Equal(93944, commands);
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
}
