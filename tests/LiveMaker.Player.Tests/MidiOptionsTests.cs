namespace LiveMaker.Player.Tests;

public sealed class MidiOptionsTests
{
    [Theory]
    [InlineData("auto")]
    [InlineData("system")]
    [InlineData("none")]
    [InlineData("local.sf2")]
    public void BankPolicyIsIndependentOfArgumentOrderAndDoesNotDisableOtherAudio(string mode)
    {
        var a = PlayerCommandLine.Parse(["game", "--midi-bank", mode, "--soundfont", "override.sf2"]);
        var b = PlayerCommandLine.Parse(["game", "--soundfont", "override.sf2", "--midi-bank", mode]);
        Assert.Equal(a, b); Assert.Equal(mode, a.MidiBank); Assert.False(a.NoAudio);
        Assert.Contains("--midi-bank", PlayerCommandLine.Help, StringComparison.Ordinal);
    }
}
