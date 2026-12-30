using System.Text.Json;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed class PlaybackSpeedTests
{
    private sealed class WallClock : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    private static LmVm StartVm(params CommandType[] commands)
    {
        var scripts = new MemoryScriptSource(); var script = new LsbScript();
        foreach (var type in commands) script.Commands.Add(new() { Type = type });
        scripts.Add("main.lsb", script);
        var vm = new LmVm(scripts, new() { CollectCoverage = true });
        vm.Start("main.lsb"); return vm;
    }

    [Theory]
    [InlineData(60, 1.0, 60, 1000)]
    [InlineData(30, 1.0, 30, 1000)]
    [InlineData(10, 1.0, 10, 1000)]
    [InlineData(60, 0.5, 60, 500)]
    [InlineData(10, 0.5, 10, 500)]
    [InlineData(60, 2.0, 160, 2000)]
    [InlineData(60, 4.0, 280, 4000)]
    public void InteractiveFramesAdvanceGameTimeAndReportActualVmTicks(int fps, double speed, int ticks, int gameMs)
    {
        // Each comment yields, so its instruction trace gives the timestamp of a real VM update.
        using var vm = StartVm(Enumerable.Repeat(CommandType.Comment, ticks).ToArray());
        vm.Options.TraceInstructions = true;
        long lastTick = 0;
        vm.Diagnostics.Trace += entry =>
        {
            if (entry.Kind != "cmd") return;
            if (speed > 1) Assert.InRange(entry.TimeMs - lastTick, 1, 16);
            lastTick = entry.TimeMs;
        };
        var clock = new PlaybackClock(); clock.SetRate(speed);
        var wall = new WallClock(); var caption = new WindowCaption("game", _ => { });
        var title = PerformanceTitle.Create(new("game") { PerfTitle = PerformancePage.Vm }, caption,
            () => new("game", vm.InstructionCount, vm.State, vm.Location), wall, () => default)!;
        var scheduler = new PlaybackScheduler(clock, title, _ => 0);
        for (int frame = 1; frame <= fps; frame++)
        {
            wall.Milliseconds = frame * 1000 / fps;
            long target = clock.UpdateTarget(wall.Milliseconds, false);
            Assert.False(scheduler.Update(vm, target, 0, 0));
            Assert.Equal(target, vm.Now);
            if (speed <= 1) Assert.Equal(frame, vm.Coverage!.Updates);
            title.Presented("game");
        }
        Assert.Equal(ticks, vm.Coverage!.Updates);
        Assert.Equal(gameMs, clock.Now); Assert.Equal(gameMs, lastTick);
        Assert.Contains($"VM {ticks} TPS", caption.Summary!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1.0, 45, 45)]
    [InlineData(2.0, 8, 16)]
    [InlineData(2.0, 0, 0)]
    public void SingleUpdateKeepsTimeAndFractionEvenOverBudget(double speed, int wallMs, int delta)
    {
        using var vm = StartVm(CommandType.Wait);
        var clock = new PlaybackClock(); clock.Restore(new(100, speed, 0, false, Fraction: .5), 0);
        var scheduler = new PlaybackScheduler(clock, null, _ => 15);
        Assert.False(scheduler.Update(vm, clock.UpdateTarget(wallMs, false), -100, 0));
        Assert.Equal(1, vm.Coverage!.Updates); Assert.Equal(delta, vm.Now);
        Assert.Equal(100 + delta, clock.Now); Assert.Equal(.5, clock.Capture(clock.Now).Fraction);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(4.0)]
    public void AcceleratedFrameClampsUnexecutedTimeAndFractionAtBudget(double speed)
    {
        using var vm = StartVm(CommandType.Wait);
        var clock = new PlaybackClock(); clock.Restore(new(0, speed, 0, false, Fraction: .5), 0);
        var scheduler = new PlaybackScheduler(clock, null, _ => vm.Coverage!.Updates * 6);
        Assert.False(scheduler.Update(vm, clock.UpdateTarget(17, false), 0, 0));
        Assert.Equal(2, vm.Coverage!.Updates); Assert.Equal(32, vm.Now);
        Assert.Equal(32, clock.Now); Assert.Equal(0, clock.Capture(clock.Now).Fraction);
        Assert.Equal(32 + (long)speed, clock.UpdateTarget(18, false));
    }

    [Fact]
    public void MaxStopsAtInputWaitAndUsesOneCappedWallStepWhileStationary()
    {
        using var vm = StartVm(CommandType.Comment, CommandType.Wait);
        var clock = new PlaybackClock(); clock.SetMax();
        var scheduler = new PlaybackScheduler(clock, null, _ => 0);
        Assert.False(scheduler.Update(vm, clock.UpdateTarget(17, false), 0, 0));
        Assert.Equal(VmState.Waiting, vm.State); Assert.Equal(2, vm.Coverage!.Updates); Assert.Equal(32, vm.Now);
        Assert.True(scheduler.Update(vm, clock.UpdateTarget(22, false), 0, 0));
        Assert.Equal(3, vm.Coverage!.Updates); Assert.Equal(37, vm.Now);
        Assert.True(scheduler.Update(vm, clock.UpdateTarget(122, false), 0, 0));
        Assert.Equal(4, vm.Coverage!.Updates); Assert.Equal(53, vm.Now);
    }

    [Theory]
    [InlineData(CommandType.Wait, VmState.Waiting, 3)]
    [InlineData(CommandType.Comment, VmState.Completed, 2)]
    public void MaxAdvancesAnActiveTimerUntilBudgetOrCompletion(CommandType command, VmState state, int ticks)
    {
        using var vm = StartVm(command);
        var timer = vm.Scene.Create("timer", SceneObjectKind.Timer);
        timer.Set(PropertyType.PR_PAUSED, false); timer.Set(PropertyType.PR_AUTOSCRAP, false);
        var clock = new PlaybackClock(); clock.SetMax();
        var scheduler = new PlaybackScheduler(clock, null, _ => vm.Coverage!.Updates * 4);
        Assert.False(scheduler.Update(vm, clock.UpdateTarget(17, false), 0, 0));
        Assert.Equal(state, vm.State); Assert.Equal(ticks, vm.Coverage!.Updates); Assert.Equal(16 * ticks, vm.Now);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MaxSplashUsesUnpausedWallTimeAndStartsGameAtZero(bool skip)
    {
        var clock = new PlaybackClock(); clock.SetRate(4); clock.SetMax();
        int starts = 0;
        var show = new StartupPresentation([new("intro.png", 500)], 1, 1, _ => new(1, 1, new byte[4]),
            Assert.Fail, () => starts++);
        void Frame(long wall, bool paused = false) => show.Advance(clock.UpdateSplash(wall, paused));

        Frame(300); Assert.Equal(300, clock.Now);
        Frame(900, true); Frame(1500, true); Assert.Equal(300, clock.Now);
        Frame(2000); Assert.Equal(300, clock.Now);
        if (skip) show.Skip();
        int end = skip ? 600 : 1100;
        const int pausedMs = 1700;
        Frame(pausedMs + end - 150);
        Assert.Equal(128, Assert.IsType<SpriteItem>(Assert.Single(show.Scene!.Items)).Alpha);
        Assert.True(show.Playing); Assert.Equal(0, starts);
        Frame(pausedMs + end + 7); // The finishing frame overshoots the fade by 7ms.
        Assert.Equal(new SplashResult("intro.png", end, skip), Assert.Single(show.Report));
        Assert.False(show.Playing); Assert.Equal(1, starts); Assert.True(clock.IsMax);
        Assert.Equal(end + 7, clock.Now); Assert.Equal(0, show.GameTime);

        using var vm = StartVm(CommandType.Wait);
        vm.Update(show.GameTime);
        var scheduler = new PlaybackScheduler(clock, null, _ => 0);
        Assert.True(scheduler.Update(vm, clock.UpdateTarget(pausedMs + end + 23, false), show.GameTime - clock.Now, 0));
        show.Advance(clock.Now);
        Assert.Equal(16, vm.Now); Assert.Equal(vm.Now, show.GameTime); Assert.Equal(1, starts);
    }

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
        using var vm = StartVm(CommandType.Wait); vm.Update(0);
        Assert.Equal(VmState.Waiting, vm.State); Assert.False(vm.HasActiveTimeProgression());
        var timer = vm.Scene.Create("timer", SceneObjectKind.Timer); timer.Set(PropertyType.PR_PAUSED, false);
        Assert.True(vm.HasActiveTimeProgression());
        timer.Set(PropertyType.PR_PAUSED, true); vm.Scene.Delete(timer.Name);
        Assert.False(vm.HasActiveTimeProgression());
    }
}
