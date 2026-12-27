using System.Text.Json;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed class PlaybackSpeedTests
{
    [Fact]
    public void PlaybackClockCarriesArbitraryFractionalRatesAndSupportsMax()
    {
        var clock = new PlaybackClock();
        clock.SetRate(.01);
        for (int wall = 1; wall <= 99; wall++) Assert.Equal(0, clock.Update(wall, false));
        Assert.Equal(1, clock.Update(100, false));
        clock.SetRate(12.5); Assert.Equal(126, clock.Update(110, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.SetRate(.009));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.SetRate(100.01));
        clock.SetMax(); Assert.True(clock.IsMax); Assert.Equal(126, clock.Update(1000, false));
        Assert.Equal(142, clock.Advance(16));
    }

    [Fact]
    public void PlaybackClockClampDiscardsDebtAndPauseDoesNotCatchUp()
    {
        var clock = new PlaybackClock(); clock.SetRate(100);
        Assert.Equal(100, clock.Update(1, false));
        Assert.Equal(200, clock.Update(2, false));
        clock.ClampNow(116); Assert.Equal(116, clock.Now);
        Assert.Equal(216, clock.Update(3, false));
        Assert.Equal(216, clock.Update(1000, true));
        Assert.Equal(216, clock.Update(1001, false));
        Assert.Equal(316, clock.Update(1002, false));
    }

    [Fact]
    public void PlaybackTimeReadsLegacyRemainderAndWritesFractionAndMax()
    {
        var old = JsonSerializer.Deserialize<PlaybackTime>("{\"Now\":12,\"Speed\":2,\"Remainder\":3,\"Paused\":false}");
        var clock = new PlaybackClock(); clock.Restore(old, 50);
        Assert.Equal(12, clock.Now); Assert.Equal(2, clock.Speed);
        clock.SetMax(); var current = clock.Capture(clock.Now);
        Assert.True(current.IsMax); Assert.InRange(current.Fraction, 0, 1);
    }

    [Fact]
    public void CaptionUsesOnePercentBoundaryAndMaxStationaryRules()
    {
        var titles = new List<string>(); var caption = new WindowCaption("Game", titles.Add);
        caption.Set("Game", null, 1, 8, 7.93, false);
        Assert.Equal("Game | 8×", titles[^1]);
        caption.Set("Game", null, 1, 8, 7.8, false);
        Assert.Equal("Game | 7.8× (8×)", titles[^1]);
        caption.Set("Game", null, 1, 1, 1.2, false);
        Assert.Equal("Game", titles[^1]);
        caption.Set("Game", null, 1, double.PositiveInfinity, 23.4, false);
        Assert.Equal("Game | 23.4× (max)", titles[^1]);
        caption.Set("Game", null, 1, double.PositiveInfinity, 23.4, true);
        Assert.Equal("Game | max", titles[^1]);
    }

    [Fact]
    public void CliSpeedAndConsoleCompletionAcceptExtendedTargets()
    {
        var eight = PlayerCommandLine.Parse(["game", "--speed", "8"]);
        Assert.Equal(8, eight.Speed); Assert.False(eight.SpeedMax);
        Assert.True(PlayerCommandLine.Parse(["game", "--speed", "max"]).SpeedMax);
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--speed", "0.001"]));
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--speed", "101"]));
        var word = CompletionWord.At("speed ", 6);
        Assert.Equal(["0.25", "0.5", "1", "2", "4", "8", "max", "edit"], word.Candidates());
    }

    [Fact]
    public void VmReportsActiveProgressionAndStableInputWaitSeparately()
    {
        var scripts = new MemoryScriptSource(); var script = new LsbScript(); script.Commands.Add(new() { Type = CommandType.Wait }); scripts.Add("wait.lsb", script);
        using var vm = new LmVm(scripts); vm.Start("wait.lsb"); vm.Update(0);
        Assert.Equal(VmState.Waiting, vm.State); Assert.False(vm.HasActiveTimeProgression());
        var timer = vm.Scene.Create("timer", SceneObjectKind.Timer); timer.Set(PropertyType.PR_PAUSED, false);
        Assert.True(vm.HasActiveTimeProgression());
        timer.Set(PropertyType.PR_PAUSED, true); vm.Scene.Delete(timer.Name);
        Assert.False(vm.HasActiveTimeProgression());
    }
}
