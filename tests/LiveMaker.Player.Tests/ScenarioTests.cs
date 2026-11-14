using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Text;
using LiveMaker.Player.Automation;

namespace LiveMaker.Player.Tests;

public sealed class ScenarioTests
{
    [Fact]
    public void JsonDefaultsSurviveSourceGenerationAndTyposFailBeforeStartingAWindow()
    {
        var document = ScenarioDocument.Parse("""{"steps":[{"action":"wait","ms":20},{"action":"click","target":"開始"}]}""");
        Assert.Equal(1, document.Version); Assert.Equal(20000, document.StepTimeoutMs);
        Assert.Equal("left", document.Steps[1].Button); Assert.Equal(160, document.Steps[0].IntervalMs);
        Assert.True(document.Steps[0].Visible);
        Assert.Throws<JsonException>(() => ScenarioDocument.Parse("""{"steps":[],"timeotMs":2}"""));
        Assert.Throws<InvalidDataException>(() => ScenarioDocument.Parse("""{"steps":[{"action":"capture","name":"../escape"}]}"""));
        Assert.Throws<InvalidDataException>(() => ScenarioDocument.Parse("""{"steps":[{"action":"click","x":10}]}"""));
    }
    [Fact]
    public void WaitAndInputUseIndependentStepClocksAndStopAdvancingAtTheCondition()
    {
        var document = ScenarioDocument.Parse("""{"steps":[{"action":"wait","ms":20},{"action":"advance","text":"next","intervalMs":10},{"action":"click","target":"menu"}]}""");
        var runner = new ScenarioRunner(document); var host = new Host();
        runner.Update(host); host.Now = 19; runner.Update(host); Assert.Empty(runner.Report(host.Now).Steps);
        host.Now = 20; runner.Update(host); Assert.Single(runner.Report(host.Now).Steps);
        host.Now = 30; runner.Update(host); Assert.Equal(1, host.Advances);
        host.Now = 35; runner.Update(host); Assert.Equal(1, host.Advances);
        host.Matched = true; host.Now = 40; runner.Update(host); Assert.Equal(1, host.Advances);
        host.Now = 41; runner.Update(host); Assert.False(runner.Finished);
        host.Now = 42; runner.Update(host); Assert.True(runner.Passed); Assert.Equal(3, host.Beginnings);
    }
    [Theory]
    [InlineData("wait", 100)]
    [InlineData("assert", 0)]
    public void FailureCapturesEvidenceAndReportsUnreachedStepsAsBlocked(string action, int timeout)
    {
        var runner = new ScenarioRunner(new() { StepTimeoutMs = 100, Steps = [new() { Action = action, Text = "missing" }, new() { Action = "capture", Name = "never" }] });
        var host = new Host(); runner.Update(host); host.Now = timeout; runner.Update(host);
        Assert.True(runner.Finished); Assert.False(runner.Passed); Assert.Equal("failure", host.Captured);
        Assert.Equal(["failed", "blocked"], runner.Report(host.Now).Steps.Select(s => s.Status));
    }
    [Fact]
    public void RejectedLoadAndExternalStopCannotProduceSuccess()
    {
        var runner = new ScenarioRunner(new() { Steps = [new() { Action = "load", Slot = 0 }] });
        var host = new Host { Reject = true }; runner.Update(host);
        Assert.Equal("failed", runner.Report(0).Status); Assert.Contains("unavailable", runner.Report(0).Steps[0].Detail!, StringComparison.Ordinal);
        var interrupted = new ScenarioRunner(new() { Steps = [new() { Action = "wait", Text = "later" }] });
        interrupted.Update(new Host()); interrupted.Fail(host, "window closed"); Assert.False(interrupted.Passed);
    }
    [Fact]
    public void CanonicalOptionsRetainAliasesAndRejectConflictingDrivers()
    {
        var old = PlayerCommandLine.Parse(["game", "--exit-ms", "80", "--frames", "12", "--capture-dir", "out", "--click-ms", "2"]);
        var current = PlayerCommandLine.Parse(["game", "--timeout-ms", "80", "--max-frames", "12", "--captures", "out", "--click-interval-ms", "2"]);
        Assert.Equal(old.ExitMs, current.ExitMs); Assert.Equal(old.Frames, current.Frames); Assert.Equal(old.ScreenshotDirectory, current.ScreenshotDirectory); Assert.Equal(old.ClickMs, current.ClickMs);
        var scenario = PlayerCommandLine.Parse(["game", "--scenario", "flow.json", "--report", "report.json", "--captures", "out"]);
        Assert.True(scenario.Hidden && scenario.VirtualTime && scenario.NoAudio);
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--scenario", "flow.json"]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlayerCommandLine.Parse(["game", "--frame-ms", "0"]));
        Assert.True(ScenarioKeys.TryGet("Alt+Enter", out var keys)); Assert.Equal([342, 257], keys);
    }
    [Fact]
    public void PauseClockDoesNotCatchUpAndScalePreservesLogicalAspect()
    {
        var clock = new PlaybackClock();
        Assert.Equal(100, clock.Update(100, false)); Assert.Equal(100, clock.Update(200, true));
        Assert.Equal(100, clock.Update(20000, true)); Assert.Equal(100, clock.Update(20100, false));
        Assert.Equal(116, clock.Update(20116, false));
        Assert.Equal((1800, 1350), WindowSizing.Size(800, 600, 1.5, 1.5));
    }
    [Fact]
    public void ProjectFocusPolicyHonorsLprAndExplicitOverrideButAllowsHiddenProgress()
    {
        string directory = TestArtifacts.DirectoryFor("focus-policy");
        File.WriteAllText(Path.Combine(directory, "live.lpr"), "[Setting]\nStopOnDeactive=1\n");
        using var files = GameFileSystem.Open(directory);
        var options = new GameOptions(directory);
        Assert.True(FocusPolicy.PauseOnInactive(options, files, new LmEncoding()));
        Assert.False(FocusPolicy.PauseOnInactive(options with { Inactive = "continue" }, files, new LmEncoding()));
        Assert.False(FocusPolicy.PauseOnInactive(options with { Hidden = true, Inactive = "pause" }, files, new LmEncoding()));
    }
    private sealed class Host : IScenarioHost
    {
        public long Now { get; set; }
        public bool Matched, Reject;
        public int Advances, Beginnings, Phase;
        public string? Captured;
        public void BeginStep() { Beginnings++; Phase = 0; }
        public bool Matches(ScenarioStep step, long elapsed) => step.Ms is { } ms ? elapsed >= ms : Matched;
        public bool Perform(ScenarioStep step) => Reject ? throw new InvalidOperationException("Save unavailable.") : ++Phase == 2;
        public void Advance() => Advances++;
        public void Capture(string name) => Captured = name;
        public ScenarioSnapshot Snapshot() => new(Now, 0, "fixture", "", []);
    }
}
