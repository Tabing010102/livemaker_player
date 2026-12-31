using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Text;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Automation;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Input;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Presentation;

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
        Assert.Throws<InvalidDataException>(() => ScenarioDocument.Parse("""{"steps":[{"action":"wait","component":"text","textFraction":0.4}]}"""));
        var restart = ScenarioDocument.Parse("""{"steps":[{"action":"save","slot":1,"caption":"test"}],"restarts":[{"steps":[{"action":"wait","savedState":1,"targets":["menu"],"timeoutMs":500}]}]}""");
        Assert.Equal(500, Assert.Single(Assert.Single(restart.Restarts).Steps).TimeoutMs);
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
    public void DesktopLaunchPlaysUntilClosedWhileAutomationKeepsItsDefaultBudget()
    {
        var game = TestArtifacts.DirectoryFor("desktop-launch");
        Assert.Equal(0, PlayerCommandLine.Parse([game]).ExitMs);
        Assert.Equal(0, PlayerCommandLine.Parse([game, "--lang", "zh-Hans"]).ExitMs);
        Assert.Equal(60000, PlayerCommandLine.Parse([game, "--hidden"]).ExitMs);
        Assert.Equal(0, PlayerCommandLine.Parse([game, "--timeout-ms", "0", "--hidden"]).ExitMs);
        Assert.Equal(123, PlayerCommandLine.Parse([game, "--timeout-ms", "123"]).ExitMs);
        var save = Core.Host.PlayerDataPaths.SaveDirectory(game);
        Assert.Equal(save, Core.Host.PlayerDataPaths.SaveDirectory(Path.Combine(game, "Game.exe")));
        Assert.Equal(save, Core.Host.PlayerDataPaths.SaveDirectory(game + Path.DirectorySeparatorChar));
        Assert.Equal(Path.Combine(Core.Host.PlayerDataPaths.Root, "saves"), Path.GetDirectoryName(save));
    }
    [Fact]
    public void CanonicalOptionsSetPlaybackLimitsAndCaptureTimes()
    {
        var options = PlayerCommandLine.Parse(["game", "--timeout-ms", "80", "--max-frames", "12", "--click-interval-ms", "2",
            "--captures", "out", "--capture-at-ms", "0,16,64", "--stop-after-pages", "3"]);
        Assert.Equal(80, options.ExitMs); Assert.Equal(12, options.Frames); Assert.Equal(2, options.ClickMs);
        Assert.Equal("out", options.ScreenshotDirectory); Assert.Equal([0L, 16L, 64L], options.CaptureTimesMs); Assert.Equal(3, options.ExitAfterPages);
        Assert.Contains("default <game-data>/cache", PlayerCommandLine.Help, StringComparison.Ordinal);
    }
    [Theory]
    [InlineData("exit-ms")]
    [InlineData("frames")]
    [InlineData("click-ms")]
    [InlineData("capture-dir")]
    [InlineData("capture-times")]
    [InlineData("exit-after-pages")]
    [InlineData("screenshot-ms")]
    public void PlayerRejectsRemovedOptions(string name)
    {
        string option = "--" + name;
        var error = Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", option, "1"]));
        Assert.Equal($"Unknown option: {option}", error.Message);
        Assert.DoesNotContain(option, PlayerCommandLine.Help, StringComparison.Ordinal);
    }
    [Fact]
    public void ScenarioRequiresReportAndCapturesAndRejectsConflictingDrivers()
    {
        var scenario = PlayerCommandLine.Parse(["game", "--scenario", "flow.json", "--report", "report.json", "--captures", "out", "--coverage"]);
        Assert.True(scenario.Hidden && scenario.VirtualTime && scenario.NoAudio && scenario.CollectCoverage);
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--scenario", "flow.json", "--report", "report.json"]));
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--scenario", "flow.json", "--captures", "out"]));
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Validate(scenario with { AutoClick = true }));
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Validate(scenario with { FrameDriver = _ => { } }));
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
    [Fact]
    public void LocalizationOptionsUseTheSharedRegistryAndTrimmableCaseInsensitiveActions()
    {
        string path = Path.Combine(TestArtifacts.DirectoryFor("scenario-localization"), "actions.json");
        File.WriteAllText(path, """[{"timeMs":12,"action":"language","value":"zh-Hans"},{"TimeMs":30,"Action":"layout"}]""");
        var options = PlayerCommandLine.Parse(["game", "--translations", "external", "--lang", "zh-Hans", "--font", "Microsoft YaHei", "--l10n-actions", path]);
        Assert.Equal("external", options.TranslationsDirectory); Assert.Equal("zh-Hans", options.Language);
        Assert.Equal("Microsoft YaHei", options.Font); Assert.Equal(2, options.LocalizationActions.Count);
        Assert.Null(options.LocalizationActions[1].Value); Assert.Equal(30, options.LocalizationActions[1].TimeMs);
        Assert.Contains("--translations", PlayerCommandLine.Help, StringComparison.Ordinal);
        Assert.Contains("F10", PlayerCommandLine.Help, StringComparison.Ordinal);
    }
    [Fact]
    public void ScenarioInputUsesTheFullLocalizationPanelExactlyOncePerFrame()
    {
        string directory = TestArtifacts.DirectoryFor("scenario-input-owner");
        using var files = GameFileSystem.Open(directory);
        var encoding = new LmEncoding();
        var scripts = new VfsScriptSource(files, encoding);
        var translations = new TranslationSession(files, scripts, encoding);
        var catalog = SystemFontCatalog.ScanSystem();
        using var fonts = new FontProvider(catalog);
        var media = new GameMediaCache(files, encoding.GameEncoding);
        var text = new VmTextMeasurer(fonts, media);
        using var vm = new LmVm(scripts, textMeasurer: text) { Files = files };
        var presenter = new ScenePresenter(vm, media, text, fonts);
        var input = new SceneInput(vm, presenter);
        var ui = new ConsoleLocale(false);
        using var overlay = new LocalizationOverlay(translations, files, vm, fonts, text, catalog) { PickerLocale = ui };
        var runner = new ScenarioRunner(new() { Steps = [
            new() { Action = "key", Key = "F6" }, new() { Action = "capture", Name = "panel" },
            new() { Action = "click", X = 0, Y = 0 }, new() { Action = "capture", Name = "closed" },
            new() { Action = "key", Key = "F6" },
            new() { Action = "key", Key = "F6" }, new() { Action = "key", Key = "F10" },
            new() { Action = "capture", Name = "bounds" }, new() { Action = "key", Key = "F10" }] });
        var host = new GameScenarioHost(); int calls = 0, frames = 0;
        for (long now = 0; now < 1000 && !runner.Finished; now += 16)
        {
            long tick = now;
            var frame = new GameFrame(vm, presenter, input, tick)
            {
                InputRouter = snapshot => { calls++; overlay.ApplyInput(input, snapshot, tick); }, IsInputBlocked = () => overlay.BlocksGameInput
            };
            host.SetFrame(frame); runner.Update(host); host.FlushInput(); frames++;
            if (frame.CaptureName == "panel")
            {
                Assert.True(overlay.Visible);
                var labels = overlay.Compose(new([]), presenter).Items.OfType<TextItem>()
                    .Select(item => string.Concat(item.Layout.Elements.Select(e => e.Text))).ToArray();
                string[] rows = [ui.Format(UiText.PathLanguage, ui[UiText.COriginal]), ui.Format(UiText.PathFont, ui[UiText.DefaultFont]),
                    ui[UiText.PathReload], ui.Format(UiText.PathLayout, ui.State(false)), ui[UiText.PathAddRow], ui[UiText.PathRemoveRow]];
                Assert.All(rows, label => Assert.Contains(label, labels));
            }
            if (frame.CaptureName == "closed") Assert.False(overlay.Visible);
            if (frame.CaptureName == "bounds") Assert.True(overlay.DebugLayout);
            Assert.Empty(vm.Input.KeysClicked); Assert.Empty(vm.Input.KeysDown);
            vm.Update(tick);
        }
        Assert.True(runner.Passed); Assert.Equal(frames, calls); Assert.False(overlay.Visible); Assert.False(overlay.DebugLayout);
    }
    [Fact]
    public void SaveAssertionsRejectWrongPagesAndLostHistoryOrReadState()
    {
        string directory = TestArtifacts.DirectoryFor("scenario-save-state");
        Directory.CreateDirectory(Path.Combine(directory, "game"));
        using var files = GameFileSystem.Open(Path.Combine(directory, "game"), saveDirectory: Path.Combine(directory, "saves"));
        var source = new MemoryScriptSource();
        var word = new TpWord();
        word.Glyphs.Add(new CharacterGlyph(LsbString.FromText("a", System.Text.Encoding.UTF8)));
        word.Glyphs.Add(new ReturnGlyph(TextBreak.Page));
        word.Glyphs.Add(new CharacterGlyph(LsbString.FromText("b", System.Text.Encoding.UTF8)));
        var insert = new LsbCommand { Type = CommandType.TextIns, NotUpdate = 1 };
        insert.Arguments["Text"] = word; insert.Arguments["Target"] = ExpressionParser.Parse("\"message\"");
        insert.Arguments["Wait"] = ExpressionParser.Parse("TRUE");
        var script = new LsbScript(); script.Commands.Add(insert); source.Add("main.lsb", script);
        var clear = new LsbScript(); clear.Commands.Add(new() { Type = CommandType.ClrHist, NotUpdate = 1 }); source.Add("clear.lsb", clear);
        var clearRead = new LsbScript(); clearRead.Commands.Add(new() { Type = CommandType.ClrRead, NotUpdate = 1 }); source.Add("read.lsb", clearRead);
        using var vm = new LmVm(source, new() { InstantText = true }) { Files = files };
        vm.AttachSaves(new(new(), files.SaveDirectory)); vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        var media = new GameMediaCache(files, new LmEncoding().GameEncoding); var text = new VmTextMeasurer(fonts, media);
        var presenter = new ScenePresenter(vm, media, text, fonts);
        var host = new GameScenarioHost(); host.SetFrame(new(vm, presenter, new SceneInput(vm, presenter), vm.Now));
        Assert.True(host.Perform(new() { Action = "save", Slot = 1, Caption = "page a" }));
        var assertion = new ScenarioStep { Action = "assert", SavedState = 1, MinHistory = 1, MinRead = 1 };
        Assert.True(host.Matches(assertion, 0));
        vm.SetProperty("message", PropertyType.PR_INDEX, 1); vm.Update(2);
        Assert.False(host.Matches(assertion, 0));
        vm.LoadGame(1); Assert.True(host.Matches(assertion, 0));
        vm.Start("clear.lsb"); vm.Update(3); Assert.False(host.Matches(assertion, 0));
        vm.LoadGame(1); vm.Start("read.lsb"); vm.Update(4); Assert.False(host.Matches(assertion, 0));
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
