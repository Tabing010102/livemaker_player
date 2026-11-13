using System.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests;

public sealed class InfrastructureSmokeTests
{
    [Fact]
    public void SyntheticFixturesAreAvailableIncludingJapaneseNames()
    {
        Assert.True(Directory.Exists(TestResources.FixturesDirectory));
        Assert.True(File.Exists(TestResources.FixturePath("game.exe")));
        Assert.True(File.Exists(TestResources.FixturePath("ゲームメイン.lsb")));
        Assert.True(File.Exists(TestResources.FixturePath("evt", "終了待ち.lsb")));
    }

    [Fact]
    public void FrameworkCodePagesProviderDecodesCp932()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

        Assert.Equal("日本語", encoding.GetString([0x93, 0xFA, 0x96, 0x7B, 0x8C, 0xEA]));
    }

    [Theory]
    [InlineData("LM_SAMPLE_GAME", "Game.exe")]
    [InlineData("LM_OFFICIAL_DIR", "mes-control/runimage/save.dat")]
    [InlineData("LM_SAMPLE_EXTRACT", "live.lpb")]
    public void ExternalResourceDirectoryContainsExpectedFile(string variableName, string relativePath)
    {
        var directory = TestResources.RequireEnvironmentDirectory(variableName);
        var file = new FileInfo(Path.Combine(directory, relativePath));

        Assert.True(file.Exists, $"Expected resource file: {file.FullName}");
        Assert.True(file.Length > 0);
    }
}
