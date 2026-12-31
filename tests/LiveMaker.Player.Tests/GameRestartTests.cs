using System.Text.Json.Nodes;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Control;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Video;
using LiveMaker.Player.Control;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Snapshots;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class GameRestartTests
{
    private const string Main = "ゲームメイン.lsb";
    private sealed class Game
    {
        internal readonly string Root = TestArtifacts.DirectoryFor(Path.Combine("restart", Guid.NewGuid().ToString("N")));
        internal readonly DebugCommandQueue Port = new();
        internal readonly PlayerLog Log = new();
        internal string DirectoryPath => Path.Combine(Root, "game");
        internal string Entry => Path.Combine(DirectoryPath, Main);
        internal string Save => Path.Combine(Root, "save");
        internal string Normal => Path.Combine(Save, "save.dat");
        internal string Snapshots => Path.Combine(Save, "snapshots");
        internal string Backup => Path.Combine(Snapshots, "before-restart.lmsnap");
        internal int Confirmations;
        internal GameOptions Options;

        internal Game(bool flip = false)
        {
            if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
            Directory.CreateDirectory(DirectoryPath); WriteEntry(7, flip);
            Options = new(DirectoryPath)
            {
                Width = 200, Height = 150, NoAudio = true, Inactive = "continue", MidiBank = "none", SaveDirectory = Save,
                ControlEnabled = false, McpEnabled = false, McpHttpEnabled = false, ConsoleLanguage = "en",
                ConfirmRestart = () => { Confirmations++; return true; }
            };
        }
        internal void WriteEntry(uint line, bool flip = false)
        {
            var script = new LsbScript(); for (int i = 0; i < 64; i++) script.CommandParameterMasks.Add([]);
            if (flip)
            {
                var effect = new LsbCommand { Type = CommandType.Flip, NotUpdate = 1 };
                foreach (string key in new[] { "Reverse", "Act", "Delete", "StopEvent", "DifferenceOnly" }) effect.Arguments[key] = ExpressionParser.Parse("0");
                effect.Arguments["Time"] = ExpressionParser.Parse("60000"); effect.Arguments["Wipe"] = ExpressionParser.Parse("1");
                effect.Arguments["Source"] = ExpressionParser.Parse("\"\""); effect.Arguments["Targets"] = new List<LiveParser>();
                effect.Arguments["Param"] = new List<LiveParser> { ExpressionParser.Parse("0"), ExpressionParser.Parse("0") };
                script.Commands.Add(effect);
            }
            script.Commands.Add(new() { Type = CommandType.Wait, LineNumber = line, NotUpdate = 1, Arguments =
                { ["Calc"] = ExpressionParser.Parse("TRUE"), ["Time"] = ExpressionParser.Parse("999999"), ["StopEvent"] = ExpressionParser.Parse("FALSE") } });
            File.WriteAllBytes(Entry, script.Write(LsbFileFormat.Utf8));
        }
        internal GameRunResult Run(Action<PresentedGameFrame> test)
        {
            int frames = 0; bool stopped = false;
            var result = GameApplication.Execute(Options with { Presented = p =>
            {
                Assert.True(++frames < 300, "Restart test did not reach its last checkpoint.");
                test(p); stopped = p.Frame.Stop;
            } }, Log, null, Port);
            Assert.Empty(result.Errors); Assert.True(stopped); return result;
        }
        internal SnapshotMetadata ReadBackup()
        {
            using var stream = File.OpenRead(Backup); return SnapshotFile.ReadHeader(stream).Metadata;
        }
    }

    [Fact]
    public async Task OnlyAnIsolatedLocalBoundaryMayRequestConfirmation()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var port = new DebugCommandQueue { Locale = new(false) };
        using var session = new DebugSession(vm, port, new()); int confirmations = 0;
        session.RestartGame = () => { confirmations++; return "confirmed"; };
        Assert.Equal(new DebugReply(false, "Unavailable in this run: restart."), session.Command("  \"ReStart\""));
        Assert.Equal(["restart"], CompletionWord.At("resta", 5).Candidates()); Assert.Empty(CompletionWord.At("restart ", 8).Candidates());
        var first = port.Submit("help restart"); var restart = port.Submit("  ReSTART "); var bad = port.Submit("restart force");
        session.RunPending(); Assert.True(first.IsCompletedSuccessfully); Assert.False(restart.IsCompleted); Assert.Equal(0, confirmations);
        session.RunPending(); Assert.Equal("confirmed", (await restart).Text); Assert.False(bad.IsCompleted);
        session.RunPending(); Assert.False((await bad).Success); Assert.Equal(1, confirmations);
    }

    [Fact]
    public void ShortcutSwallowsROnPressHoldAndReleaseEvenAcrossModalOrModifierChanges()
    {
        const int r = 'R', ctrl = 341, shift = 344, alt = 342;
        int count = 0; bool held = false;
        var press = LocalizationOverlay.EmptyInput with { PressedKeys = [r, 'A'], DownKeys = [ctrl, shift, r], Text = "R" };
        (PlayerInput Input, bool Handled) Key(PlayerInput input, bool allow = true) => PlayerWindow.ApplyRestartShortcut(input, allow, () => count++, ref held);
        Assert.Same(press, Key(press, false).Input);
        foreach (int[] keys in new int[][] { [ctrl, r], [shift, r], [ctrl, shift, alt, r] }) Assert.False(Key(press with { DownKeys = keys }).Handled);
        var start = Key(press); Assert.True(start.Handled); Assert.True(held); Assert.Empty(start.Input.Text);
        Assert.Equal([(int)'A'], start.Input.PressedKeys); Assert.Equal([ctrl, shift], start.Input.DownKeys);
        var repeat = Key(press with { DownKeys = [r], Text = "" }, false); Assert.False(repeat.Handled); Assert.True(held);
        Assert.DoesNotContain(r, repeat.Input.PressedKeys); Assert.Empty(repeat.Input.DownKeys);
        var release = Key(LocalizationOverlay.EmptyInput with { ReleasedKeys = [r, 'B'] }, false);
        Assert.Equal([(int)'B'], release.Input.ReleasedKeys); Assert.False(held); Assert.Equal(1, count);
        Assert.True(Key(press with { ReleasedKeys = [r] }).Handled); Assert.False(held); Assert.Equal(2, count);
    }

    [Fact]
    public void WindowRestartsBeforeFirstF3AndTheLateConsoleCanRestartAgain()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows F3 routing");
        var g = new Game(); int step = 0; LmVm? previous = null;
        DebugCommandQueue? port = null; Task<DebugReply>? reply = null;
        var windows = new AgentControlLifecycleTests.StubDebugWindows();
        var options = g.Options with
        {
            DebugConsole = false,
            Presented = p =>
            {
                var f = p.Frame; var window = f.Window!;
                switch (step++)
                {
                    case 0:
                        Assert.Null(port); Assert.NotNull(window.RestartGame); previous = f.Vm;
                        window.RestartGame(); Assert.Equal(0, g.Confirmations); break;
                    case 1:
                        Assert.True(p.Restored); Assert.NotSame(previous, f.Vm); Assert.Null(port); Assert.Equal(1, g.Confirmations);
                        Assert.Equal("restart", g.ReadBackup().AutoKind);
                        Assert.Contains(g.Log.Recent(), l => l.Source == LogSource.Console && l.Message == "Game restarted (saved pre-restart snapshot).");
                        previous = f.Vm;
                        WindowShellTests.PostInput(window.Handle, 0x100, 0x72, 1);
                        WindowShellTests.PostInput(window.Handle, 0x101, 0x72, 1); break;
                    case 2:
                        Assert.NotNull(port); Assert.NotNull(windows.AttachedHost);
                        reply = port.Submit("restart"); Assert.Equal(1, g.Confirmations); break;
                    case 3:
                        Assert.True(reply!.Result.Success, reply.Result.Text); Assert.True(p.Restored); Assert.NotSame(previous, f.Vm);
                        Assert.Equal(2, g.Confirmations); Assert.Equal(1, port!.SessionGeneration); f.Stop = true; break;
                    default: Assert.Fail("Unexpected frame after restart."); break;
                }
            }
        };
        var result = GameApplication.Execute(options, g.Log, null, offscreenWindows: (queue, _, _) => { port = queue; return windows; });
        Assert.Empty(result.Errors); Assert.Equal(4, step);
    }

    [Fact]
    public void HeldRestartShortcutSavesAndRestoresWithoutStuckModifiers()
    {
        var g = new Game(); int step = 0; LmVm? old = null; Task<DebugReply>? reply = null;
        g.Run(p =>
        {
            var f = p.Frame; var window = f.Window!;
            switch (step++)
            {
                case 0:
                    f.Vm.Input.KeysDown.Add(17); reply = g.Port.Submit("snapshot save"); break;
                case 1:
                    Assert.Equal(new DebugReply(false, "Cannot save now: a key or mouse button is held."), reply!.Result);
                    old = f.Vm; old.Files!.WriteAllBytes("mem:marker", [7]);
                    // Leave a physical key down on the hidden HWND through confirmation, independently of the VM input.
                    if (OperatingSystem.IsWindows())
                    {
                        WindowShellTests.PostInput(window.Handle, 0x100, 'R', 0x00130001);
                        Assert.True(window.InputHeld);
                    }
                    var pressed = LocalizationOverlay.EmptyInput with { PressedKeys = ['R'], DownKeys = [341, 340, 'R'], Text = "R" };
                    var filtered = window.FilterRestartShortcut(pressed, allowRestart: true);
                    Assert.True(filtered.Handled); f.Input.Apply(filtered.Input); Assert.True(old.Input.KeysDown.SetEquals([16, 17]));
                    Assert.Equal(0, g.Confirmations); break;
                case 2:
                    if (OperatingSystem.IsWindows()) WindowShellTests.PostInput(window.Handle, 0x101, 'R', unchecked((int)0xc0130001));
                    Assert.True(p.Restored); Assert.Empty(old!.Input.KeysDown); Assert.Empty(f.Vm.Input.KeysDown);
                    Assert.Equal("restart", g.ReadBackup().AutoKind); Assert.False(f.Vm.Files!.Exists("mem:marker"));
                    Assert.DoesNotContain(g.Log.Recent(), l => l.Message.StartsWith("Skipped pre-restart snapshot:", StringComparison.Ordinal));
                    break;
                case 3: reply = g.Port.Submit("snapshot restore before-restart"); break;
                case 4:
                    Assert.True(reply!.Result.Success, reply.Result.Text); Assert.True(p.Restored); Assert.Empty(f.Vm.Input.KeysDown);
                    Assert.Equal(new byte[] { 7 }, f.Vm.Files!.ReadAllBytes("mem:marker")); f.Stop = true; break;
            }
        });
    }

    [Fact]
    public void RestartSeesEditCompositionBeforeReleasingInput()
    {
        var g = new Game(); Task<DebugReply>? restart = null;
        g.Run(p =>
        {
            var vm = p.Frame.Vm;
            if (restart is null)
            {
                vm.Scene.Create("edit", SceneObjectKind.Edit); Assert.True(vm.FocusControl("edit")); vm.SetEditComposition("字", 1);
                restart = g.Port.Submit("restart"); return;
            }
            Assert.True(p.Restored); Assert.Equal(new DebugReply(true, "Game restarted."), restart.Result);
            Assert.False(File.Exists(g.Backup));
            Assert.Contains(g.Log.Recent(), l => l.Message == g.Port.Locale.Format(UiText.RestartBackupSkipped, g.Port.Locale[UiText.SnapWhyIme]));
            p.Frame.Stop = true;
        });
    }

    [Fact]
    public void ColdStartKeepsNormalProgressAndRestoresThePriorFrameFromTheAutoSlot()
    {
        var g = new Game(flip: true); int step = 0; LmVm? previous = null; long savedTime = 0;
        Task<DebugReply>? restart = null, list = null, restore = null; Task<BrowserSlice>? inspection = null;
        Task<DebugReply>? stale = null; Task<bool>? setup = null; Task<int>? lockCount = null;
        g.Run(probe =>
        {
            var f = probe.Frame; var vm = f.Vm; var db = vm.Expressions.Database;
            switch (step)
            {
                case 0:
                    Assert.NotNull(vm.Flip); previous = vm;
                    vm.Expressions.Variables.Declare("score", OperandType.Integer, VariableScope.Global, () => 1);
                    vm.Expressions.Variables.Declare("unlock", OperandType.Integer, VariableScope.Status, () => 2);
                    Assert.True(vm.SaveGame(4, "manual"));
                    vm.Expressions.Variables.Find("unlock")!.Variable.SetScalar(8);
                    foreach (var name in new[] { "temporary", "persistent" })
                    {
                        db.Create(name, name == "persistent"); db.Active!.AddField("points", OperandType.Integer, 4); db.Active.Insert([77], vm.Expressions.Bytes);
                    }
                    vm.Scene.Create("box", SceneObjectKind.Box); vm.Scene.Create("timer", SceneObjectKind.Timer);
                    vm.SetProperty("timer", PropertyType.PR_DELAY, 10000);
                    vm.Files!.WriteAllBytes("mem:private", [42]); vm.Files.WriteAllBytes("save:kept", [12]);
                    Assert.True(vm.Expressions.Evaluator.Evaluate("SaveScreen(\"save:temporary.gal\",2,2,FALSE,1)").AsBool());
                    setup = g.Port.Post(s =>
                    {
                        s.Variables.RecordSnapshot(null);
                        Assert.True(s.Command("set global:score 5").Success); Assert.True(s.Command("lock global:score 7").Success);
                        var page = s.Variables.Browse(new(new(), 0, 10));
                        return page.CanUndo && page.Snapshot is not null && s.Variables.CaptureLocks().Length == 1;
                    });
                    break;
                case 1:
                    Assert.True(setup!.Result); savedTime = vm.Now;
                    restart = g.Port.Submit("restart"); stale = g.Port.InspectorCommand("set status:unlock 99", g.Port.SessionGeneration); break;
                case 2:
                    Assert.True(probe.Restored); Assert.NotSame(previous, vm); Assert.Equal(1, g.Port.SessionGeneration);
                    Assert.Equal(new DebugReply(true, "Game restarted (saved pre-restart snapshot)."), restart!.Result);
                    Assert.True(f.Localization.HasActiveToast); Assert.Equal("restart", g.ReadBackup().AutoKind);
                    Assert.False(File.Exists(Path.Combine(g.Snapshots, "before-restore.lmsnap")));
                    Assert.Equal(0, vm.Now); Assert.Equal(0, vm.InstructionCount); Assert.Null(vm.Flip); Assert.Empty(vm.Scene.Objects);
                    Assert.Null(vm.Expressions.Variables.Find("score")); Assert.Null(db.Find("temporary"));
                    Assert.Equal(77, db.Find("persistent")!.Records[0][0].AsInt()); Assert.Equal(8, vm.Expressions.Variables.Find("unlock")!.Variable.Get().AsInt());
                    Assert.Equal("manual", vm.GetSaveCaption(4)); Assert.False(vm.Files!.Exists("mem:private")); Assert.False(vm.Files.Exists("save:temporary.gal"));
                    Assert.Equal(new byte[] { 12 }, vm.Files.ReadAllBytes("save:kept"));
                    inspection = g.Port.Browse(new(new(VarCategory.Recent), 0, 10)); break;
                case 3:
                    Assert.True(stale!.IsCanceled); Assert.Equal(8, vm.Expressions.Variables.Find("unlock")!.Variable.Get().AsInt());
                    Assert.True(vm.InstructionCount > 0); Assert.NotNull(vm.Flip);
                    Assert.False(inspection!.Result.CanUndo); Assert.False(inspection.Result.CanRedo); Assert.Null(inspection.Result.Snapshot); Assert.Equal(0, inspection.Result.Total);
                    lockCount = g.Port.Post(s => s.Variables.CaptureLocks().Length); list = g.Port.Submit("snapshot list auto"); break;
                case 4:
                    if (!list!.IsCompleted) return;
                    Assert.Equal(0, lockCount!.Result); Assert.Contains("before-restart", list.Result.Text, StringComparison.Ordinal);
                    Assert.Contains("(auto, before restart)", list.Result.Text, StringComparison.Ordinal);
                    restore = g.Port.Submit("snapshot restore before-restart"); break;
                case 5:
                    Assert.True(restore!.Result.Success, restore.Result.Text); Assert.True(probe.Restored); Assert.Equal(2, g.Port.SessionGeneration);
                    Assert.Equal(savedTime, vm.Now); Assert.NotNull(vm.Flip); Assert.NotNull(vm.Scene.Find("box")); Assert.NotNull(vm.Scene.Find("timer"));
                    Assert.Equal(77, db.Find("temporary")!.Records[0][0].AsInt()); Assert.Equal(new byte[] { 42 }, vm.Files!.ReadAllBytes("mem:private"));
                    var score = vm.Expressions.Variables.Find("score")!.Variable; score.SetScalar(11); Assert.Equal(7, score.Get().AsInt());
                    Assert.Equal("restart", g.ReadBackup().AutoKind); Assert.True(File.Exists(Path.Combine(g.Snapshots, "before-restore.lmsnap")));
                    f.Stop = true; break;
            }
            step++;
        });
        Assert.Equal(1, g.Confirmations);
    }

    [Fact]
    public void CancellationAndBadEntryLeaveTheLiveVmAndDiskAloneAndRetryReadsNewScript()
    {
        var g = new Game(); LmVm? old = null; int step = 0; long at = 0; byte[]? original = null; Task<DebugReply>? reply = null;
        g.Options = g.Options with { ConfirmRestart = () => { if (++g.Confirmations != 1) return true; Thread.Sleep(500); return false; } };
        g.Run(probe =>
        {
            var vm = probe.Frame.Vm;
            switch (step++)
            {
                case 0:
                    Assert.Equal(7u, vm.Location!.Line); old = vm;
                    vm.Expressions.Variables.Declare("keep", OperandType.Integer, VariableScope.Status, () => 1);
                    Assert.True(vm.SaveGame(1, "disk")); vm.Expressions.Variables.Find("keep")!.Variable.SetScalar(2);
                    vm.Files!.WriteAllBytes("mem:live", [1]); original = File.ReadAllBytes(g.Normal);
                    reply = g.Port.Submit("restart"); break;
                case 1:
                    Assert.Equal(new DebugReply(true, "Restart cancelled."), reply!.Result); Assert.Same(old, vm); at = vm.Now;
                    Assert.Equal(original, File.ReadAllBytes(g.Normal)); Assert.False(File.Exists(g.Backup)); break;
                case 2:
                    Assert.InRange(vm.Now - at, 0, 400); File.Delete(g.Entry); reply = g.Port.Submit("restart"); break;
                case 3:
                    Assert.False(reply!.Result.Success); Assert.StartsWith("Could not restart the game:", reply.Result.Text, StringComparison.Ordinal);
                    Assert.Equal(0, g.Port.SessionGeneration); Assert.Same(old, vm); Assert.False(probe.Restored);
                    Assert.True(vm.Files!.Exists("mem:live")); Assert.Equal(2, vm.Expressions.Variables.Find("keep")!.Variable.Get().AsInt());
                    Assert.Equal(original, File.ReadAllBytes(g.Normal)); Assert.False(File.Exists(g.Backup));
                    g.WriteEntry(99); reply = g.Port.Submit("restart"); break;
                case 4:
                    Assert.True(reply!.Result.Success, reply.Result.Text); Assert.NotSame(old, vm); Assert.Equal(0, vm.Now); break;
                case 5:
                    Assert.Equal(99u, vm.Location!.Line); Assert.Equal(2, vm.Expressions.Variables.Find("keep")!.Variable.Get().AsInt());
                    probe.Frame.Stop = true; break;
            }
        });
    }

    [Fact]
    public void BackupIoIsOptionalButNormalCommitIsRequired()
    {
        var g = new Game(); int step = 0; Task<DebugReply>? reply = null; LmVm? old = null;
        g.Run(p =>
        {
            switch (step++)
            {
                case 0:
                    old = p.Frame.Vm; Directory.CreateDirectory(g.Normal); reply = g.Port.Submit("restart"); break;
                case 1:
                    Assert.False(reply!.Result.Success); Assert.Same(old, p.Frame.Vm); Assert.Equal(0, g.Port.SessionGeneration);
                    Assert.True(File.Exists(g.Backup)); Directory.Delete(g.Normal); File.Delete(g.Backup); Directory.CreateDirectory(g.Backup);
                    reply = g.Port.Submit("restart"); break;
                case 2:
                    Assert.Equal(new DebugReply(true, "Game restarted."), reply!.Result); Assert.NotSame(old, p.Frame.Vm);
                    Assert.True(File.Exists(g.Normal)); Assert.Empty(Directory.GetFiles(g.Snapshots, "*.tmp"));
                    Assert.Contains(g.Log.Recent(), l => l.Level == LogLevel.Warn && l.Message.StartsWith("Skipped pre-restart snapshot:", StringComparison.Ordinal));
                    p.Frame.Stop = true; break;
            }
        });
    }

    [Fact]
    public void PlayingMovieSkipsBackupAndRetiresDecoderAndAudioBeforeReturn()
    {
        string? media = Environment.GetEnvironmentVariable("LM_TEST_MEDIA");
        if (media is null || Environment.GetEnvironmentVariable("LM_FFMPEG_DIR") is null) Assert.Skip("Set LM_TEST_MEDIA and LM_FFMPEG_DIR.");
        var g = new Game(); var bytes = File.ReadAllBytes(Path.Combine(media, "movie.avi"));
        Task? worker = null; FfmpegVideoHost? old = null; Task<DebugReply>? reply = null; int count = 0;
        g.Run(p =>
        {
            var vm = p.Frame.Vm;
            if (worker is not null)
            {
                Assert.True(worker.IsCompletedSuccessfully); Assert.Null(old!.GetFrame("movie")); Assert.False(old.GetPlayback("movie").Playing);
                Assert.NotSame(old, vm.Video); Assert.Empty(vm.Scene.Objects); Assert.False(File.Exists(g.Backup));
                Assert.Equal(new DebugReply(true, "Game restarted."), reply!.Result);
                if (++count == 2) { p.Frame.Stop = true; return; }
            }
            vm.Files!.WriteAllBytes("mem:movie.avi", bytes); vm.Scene.Create("movie", SceneObjectKind.Movie);
            vm.SetProperty("movie", PropertyType.PR_SOURCE, "mem:movie.avi"); vm.Video.Play("movie", true, vm.Now);
            old = Assert.IsType<FfmpegVideoHost>(vm.Video); Assert.True(old.GetPlayback("movie").Playing);
            worker = old.PictureWorker("movie"); reply = g.Port.Submit("restart");
        });
        Assert.Equal(2, g.Log.Recent().Count(l => l.Level == LogLevel.Warn && l.Message == "Skipped pre-restart snapshot: a video is playing."));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KeepsTheWindowAudioAndLocaleButResetsSpeedAndDoesNotReplayLoadSlot(bool max)
    {
        var g = new Game(); int step = 0;
        using (var files = GameFileSystem.Open(g.DirectoryPath, saveDirectory: g.Save))
        using (var seed = LmVm.FromGame(files))
        {
            seed.Update(0); seed.Expressions.Variables.Declare("fromSlot", OperandType.Integer, VariableScope.Global, () => 4);
            Assert.True(seed.SaveGame(2, "initial"));
        }
        var external = Directory.CreateDirectory(Path.Combine(g.Root, "pack", "zh")).FullName;
        var manifest = new TranslationManifest { Language = "zh", DisplayName = "External" };
        LocalizationJson.Write(Path.Combine(external, "manifest.json"), manifest, LocalizationJson.Context.TranslationManifest);
        g.Options = g.Options with { LoadSlot = 2, Speed = 1.5, SpeedMax = max, PerfTitle = PerformancePage.Vm };
        Task<DebugStatus>? status = null; Task<DebugReply>[] changes = []; PlayerWindow? window = null; AudioMixer? mixer = null;
        (int, int) size = default; bool full = max && OperatingSystem.IsWindows();
        g.Run(p =>
        {
            var f = p.Frame; var vm = f.Vm; var current = f.Window!;
            switch (step++)
            {
                case 0:
                    Assert.NotNull(vm.Expressions.Variables.Find("fromSlot")); window = current; mixer = ((MixerAudioHost)vm.Audio).Mixer;
                    f.Localization.AddTranslation(external); if (OperatingSystem.IsWindows()) f.Localization.ApplyAction("font", "Arial");
                    f.Localization.CommitScale(130);
                    changes = [g.Port.Submit("speed 3"), g.Port.Submit("volume 37"), g.Port.Submit("mute on"), g.Port.Submit("scale 0.5"),
                        g.Port.Submit(full ? "full on" : "full off"), g.Port.Submit("savedir mode player-data")]; break;
                case 1:
                    Assert.All(changes, t => Assert.True(t.Result.Success, t.Result.Text)); size = (current.FramebufferWidth, current.FramebufferHeight);
                    Assert.Equal(full, current.Fullscreen); Assert.Equal("zh", f.Localization.Language);
                    var builtIn = Directory.CreateDirectory(Path.Combine(g.DirectoryPath, "translations", "zh")).FullName;
                    LocalizationJson.Write(Path.Combine(builtIn, "manifest.json"), new TranslationManifest { Language = "zh", DisplayName = "Built-in" }, LocalizationJson.Context.TranslationManifest);
                    Assert.NotNull(current.RestartGame); current.RestartGame(); Assert.Equal(0, g.Confirmations); break;
                case 2:
                    Assert.True(p.Restored); Assert.Same(window, current); Assert.Equal(size, (current.FramebufferWidth, current.FramebufferHeight));
                    Assert.Equal(full, current.Fullscreen); Assert.Equal(full, vm.Expressions.Resolve("@FullScr")!.Value.AsBool());
                    Assert.Null(vm.Expressions.Variables.Find("fromSlot")); Assert.Equal("initial", vm.GetSaveCaption(2)); Assert.Equal(g.Normal, vm.Saves!.Path);
                    Assert.Equal("zh#2", f.Localization.Language); Assert.Equal(external, f.Localization.CurrentSource); Assert.Equal(130, f.Localization.FontScale);
                    if (OperatingSystem.IsWindows()) Assert.Equal("Arial", f.Localization.FontOverride);
                    var active = ((MixerAudioHost)vm.Audio).Mixer; Assert.NotSame(mixer, active); Assert.Equal(37, active.MasterVolume); Assert.True(active.Muted);
                    status = g.Port.Status(); break;
                case 3:
                    var player = status!.Result.Player!; Assert.Equal(max, player.SpeedIsMax); if (!max) Assert.Equal(1.5, player.Speed);
                    Assert.Equal(PerformancePage.Vm, player.Perf); Assert.Equal(7u, vm.Location!.Line); Assert.Equal(1, g.Confirmations);
                    current.SetFullscreen(false); f.Stop = true; break;
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestartReplaysSplashUnlessDisabledAndChecksItsEntryBeforePublication(bool noSplash)
    {
        var g = new Game(); int step = 0; Task<DebugReply>? reply = null;
        var lang = Directory.CreateDirectory(Path.Combine(g.DirectoryPath, "translations", "zh")).FullName;
        using (var png = File.Create(Path.Combine(g.DirectoryPath, "intro.png"))) StandardImageCodec.WritePng(new(1, 1, new byte[4]), png);
        LocalizationJson.Write(Path.Combine(lang, "manifest.json"), new TranslationManifest { Language = "zh", DisplayName = "中文", Splash = [new("intro.png", 500)] }, LocalizationJson.Context.TranslationManifest);
        g.Options = g.Options with { Hidden = true, VirtualTime = true, Frames = 120, FrameMs = 100, Language = "zh", NoSplash = noSplash };
        var early = g.Port.Submit("restart");
        var result = g.Run(p =>
        {
            switch (step++)
            {
                case 0:
                    Assert.True(p.Restored); Assert.Equal(new DebugReply(true, "Game restarted."), early.Result); Assert.False(File.Exists(g.Backup)); break;
                case 1:
                    Assert.True(p.Frame.Vm.InstructionCount > 0); File.Delete(g.Entry); reply = g.Port.Submit("restart"); break;
                case 2:
                    Assert.False(reply!.Result.Success); Assert.False(p.Restored); Assert.Equal(1, g.Port.SessionGeneration);
                    Assert.False(File.Exists(g.Backup)); p.Frame.Stop = true; break;
            }
        });
        Assert.Equal(noSplash ? 0 : 1, result.Splash.Count);
        Assert.Contains(g.Log.Recent(), line => line.Message == "Skipped pre-restart snapshot: the game is still starting.");
    }

    [Fact]
    public void RepeatedRestartsUseCurrentPacksAndReleaseOldFilesAndCursorHandles()
    {
        var g = new Game(); var pack = Directory.CreateDirectory(Path.Combine(g.Root, "added")).FullName;
        using (var png = File.Create(Path.Combine(pack, "picture.png"))) StandardImageCodec.WritePng(new(1, 1, new byte[4]), png);
        int count = 0; string? plain = null, added = null; GameFileSystem? old = null; Task<DebugReply>? reply = null;
        g.Run(p =>
        {
            var files = p.Frame.Vm.Files!; var window = p.Frame.Window!;
            if (old is not null)
            {
                Assert.True(p.Restored); Assert.True(reply!.Result.Success, reply.Result.Text); Assert.NotSame(old, files);
                Assert.Throws<ObjectDisposedException>(() => old.ReadAllBytes(Main));
                Assert.Empty(window.CursorSource); Assert.Equal(0, window.LoadedCursors);
                var identity = g.ReadBackup().Identity.Resources;
                if (count % 2 == 0) { Assert.Single(files.AssetPacks); added ??= identity; Assert.Equal(added, identity); Assert.NotEqual(plain, added); }
                else { Assert.Empty(files.AssetPacks); plain ??= identity; Assert.Equal(plain, identity); }
            }
            if (count == 6) { p.Frame.Stop = true; return; }
            if (OperatingSystem.IsWindows())
            {
                var errors = new List<string>();
                window.SetCursorSource("missing.cur", _ => throw new FileNotFoundException(), errors.Add);
                window.SetCursorSource("missing.cur", _ => throw new FileNotFoundException(), errors.Add); Assert.Single(errors);
                window.SetCursorSource("custom.cur", _ => Cursor(), errors.Add); Assert.Single(errors); Assert.Equal(1, window.LoadedCursors);
            }
            if (count % 2 == 1) files.MountAssetPack(pack); else files.ClearAssetPacks();
            old = files; reply = g.Port.Submit("restart"); count++;
        });
        Assert.Equal(6, g.Port.SessionGeneration);
        static byte[] Cursor()
        {
            // CUR directory, 16x16 BGRA DIB and its 32-bit-aligned monochrome AND mask.
            using var data = new MemoryStream(); using var writer = new BinaryWriter(data);
            writer.Write(new byte[] { 0, 0, 2, 0, 1, 0, 16, 16, 0, 0, 0, 0, 0, 0 });
            writer.Write(40 + 1024 + 64); writer.Write(22); writer.Write(40); writer.Write(16); writer.Write(32);
            writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(new byte[24 + 1024 + 64]); return data.ToArray();
        }
    }

    [Fact]
    public void AgentRestoreWaitsForBoundaryAndFollowingSnapshotsTrackTheRestoredMount()
    {
        var g = new Game(); g.Options = g.Options with { ControlEnabled = true };
        var attached = g.Port.Post(s => s.AgentControl!);
        int step = 0; LmVm? cold = null; Task<ControlIpcResponse>? restore = null; Task<DebugReply>? save = null;
        g.Run(p =>
        {
            var vm = p.Frame.Vm;
            switch (step)
            {
                case 0:
                    vm.Files!.WriteAllBytes("mem:prior", [8]); _ = g.Port.Submit("restart"); break;
                case 1:
                    Assert.True(p.Restored); cold = vm; Assert.False(vm.Files!.Exists("mem:prior"));
                    var host = attached.Result;
                    restore = host.HandleIpcAsync(new("2.0", 1, host.Instance.Token, "cli", "snapshot_restore",
                        ControlJson.ToElement(new JsonObject { ["id"] = "before-restart" })), TestContext.Current.CancellationToken);
                    break;
                case 2:
                    Assert.Same(cold, vm); Assert.False(p.Restored); Assert.False(restore!.IsCompleted); break;
                case 3:
                    Assert.True(p.Restored); Assert.NotSame(cold, vm); Assert.True(vm.Files!.Exists("mem:prior"));
                    var pack = Directory.CreateDirectory(Path.Combine(g.Root, "after-restore")).FullName;
                    using (var png = File.Create(Path.Combine(pack, "picture.png"))) StandardImageCodec.WritePng(new(1, 1, new byte[4]), png);
                    vm.Files.MountAssetPack(pack); save = g.Port.Submit("snapshot save"); break;
                case 4:
                    if (!save!.IsCompleted || !restore!.IsCompleted) return;
                    Assert.Null(restore.Result.Error); Assert.True(restore.Result.Result!.Value.GetProperty("success").GetBoolean());
                    Assert.True(save.Result.Success, save.Result.Text);
                    using (var file = File.OpenRead(Assert.Single(Directory.GetFiles(g.Snapshots, "*.lmsnap"),
                        path => !Path.GetFileName(path).StartsWith("before-", StringComparison.Ordinal))))
                        Assert.NotEqual(g.ReadBackup().Identity.Resources, SnapshotFile.ReadHeader(file).Metadata.Identity.Resources);
                    p.Frame.Stop = true; break;
            }
            step++;
        });
    }

    [Fact]
    public void AgentCommandsCannotConfirmAndRestartCancelsPauseStepsAndPendingInputWithoutDisconnecting()
    {
        var g = new Game(); g.Options = g.Options with { ControlEnabled = true, McpEnabled = true };
        int step = 0; AgentControlHost? host = null; ControlInstance? instance = null;
        Task<ControlIpcResponse>? remote = null, paused = null, stepping = null, click = null, waiting = null;
        Task<ControlIpcResponse> Send(string action, JsonObject args, string client = "cli") =>
            host!.HandleIpcAsync(new("2.0", step, host.Instance.Token, client, action, ControlJson.ToElement(args)), TestContext.Current.CancellationToken);
        var attached = g.Port.Post(s => s.AgentControl!);
        g.Run(p =>
        {
            switch (step)
            {
                case 0:
                    host = attached.Result; instance = host.Instance;
                    remote = Send("cmd", new() { ["command"] = "  ReSTART" }, "mcp-stdio"); paused = Send("pause", new()); break;
                case 1:
                    if (!remote!.IsCompleted || !paused!.IsCompleted) return;
                    Assert.Equal("Unavailable in this run: restart.", remote.Result.Error!.Message); Assert.Null(paused.Result.Error);
                    Assert.True(host!.VmPausedByAgent); Assert.Equal(0, g.Confirmations); _ = g.Port.Submit("restart"); break;
                case 2:
                    Assert.True(p.Restored); Assert.False(host!.VmPausedByAgent); Assert.Equal(instance, host.Instance);
                    stepping = Send("step", new() { ["frames"] = 2 }); click = Send("click", new() { ["x"] = 5, ["y"] = 6 });
                    waiting = Send("wait", new() { ["ms"] = 30000 }); break;
                case 3:
                    Assert.False(click!.IsCompleted); Assert.False(waiting!.IsCompleted); host!.SetPaused(true);
                    _ = g.Port.Submit("restart"); break;
                case 4:
                    Assert.True(p.Restored); Assert.True(host!.Paused); Assert.False(host.VmPausedByAgent); break;
                case 5: break;
                case 6:
                    if (!click!.IsCompleted || !waiting!.IsCompleted || !stepping!.IsCompleted) return;
                    Assert.Null(stepping.Result.Error); Assert.Equal("session_changed", click.Result.Error!.Code); Assert.Equal("session_changed", waiting.Result.Error!.Code);
                    Assert.False(host!.VmPausedByAgent); Assert.True(host.Paused); Assert.True(p.Frame.Vm.InstructionCount > 0);
                    Assert.Equal(instance, host.Instance); Assert.True(host.Snapshot().Requests.Count >= 5); Assert.Equal(2, g.Confirmations);
                    p.Frame.Stop = true; break;
            }
            step++;
        });
    }
}
