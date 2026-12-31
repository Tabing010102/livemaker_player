using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class P2AudioUxTests
{
    [Fact]
    public void AudioPreferencesRoundTripAndResetOmitDefaults()
    {
        string root = PerformanceSettingsTests.Scratch();
        var settings = PerformanceSettingsTests.Load(root);
        settings.MasterVolume.Set(80); settings.Muted.Set(true); settings.SaveGlobal();

        var loaded = PerformanceSettingsTests.Load(root);
        Assert.Equal(80, loaded.MasterVolume.Value); Assert.True(loaded.Muted.Value);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(loaded.GlobalPath))!.AsObject();
        Assert.Equal(80, (int)json["masterVolume"]!); Assert.True((bool)json["muted"]!);

        loaded.Reset();
        Assert.Equal(100, loaded.MasterVolume.Value); Assert.False(loaded.Muted.Value);
        json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(loaded.GlobalPath))!.AsObject();
        Assert.False(json.ContainsKey("masterVolume")); Assert.False(json.ContainsKey("muted"));
    }

    [Fact]
    public async Task MuteVolumeCommandsPersistApplyAndCompleteAtTheGameSafePoint()
    {
        string root = PerformanceSettingsTests.Scratch();
        var settings = PerformanceSettingsTests.Load(root);
        using var mixer = new AudioMixer();
        using var recording = new PerformanceRecording(root, () => "test", () => default,
            () => PerformanceSettingsTests.Example(settings.Budgets), TimeProvider.System);
        settings.MasterAudio.Rebind(mixer);
        var performance = new PerformanceCommands(settings, recording, () => PerformanceSettingsTests.Example(settings.Budgets), _ => { }, () => 1, false, () => { });
        int writes = 0; settings.GlobalSaved += () => writes++;
        using var vm = new LmVm(new MemoryScriptSource());
        var queue = new DebugCommandQueue { Locale = new(false) };
        using var session = new DebugSession(vm, queue, new()) { Player = new Host(performance) };

        async Task<DebugReply> Run(string command)
        {
            var result = queue.Submit(command); Assert.False(result.IsCompleted);
            session.RunPending(); return await result;
        }

        Assert.Equal("Volume: 100%", (await Run("volume")).Text);
        Assert.True((await Run("volume 100")).Success); Assert.True((await Run("mute off")).Success);
        Assert.Equal(0, writes); Assert.False(File.Exists(settings.GlobalPath));
        Assert.True((await Run("mute on")).Success);
        Assert.True((await Run("mute on")).Success); Assert.Equal(1, writes);
        Assert.Equal(UiText.PsDefault, settings.MasterVolume.Source);
        Assert.Equal("Mute: on (volume 100%)", (await Run("volume")).Text);
        Assert.Equal("Muted (Ctrl+M to unmute)", PlayerCommands.AudioToast(performance, new(false)));
        Assert.True((await Run("mute off")).Success);
        Assert.Equal("Volume: 100%", (await Run("volume")).Text);
        Assert.Equal("Volume: 100%", PlayerCommands.AudioToast(performance, new(false)));
        Assert.True((await Run("volume 80")).Success);
        Assert.Equal(80, mixer.MasterVolume); Assert.False(mixer.Muted);
        Assert.Contains("Mute: on", (await Run("mute on")).Text, StringComparison.Ordinal);
        Assert.True(mixer.Muted);
        Assert.True((await Run("volume +10")).Success);
        Assert.Equal(90, mixer.MasterVolume); Assert.False(mixer.Muted);
        Assert.Equal(["on", "off"], CompletionWord.At("mute ", 5).Candidates());
        Assert.Equal(["0", "25", "50", "75", "100", "+10", "-10", "reset", "edit"], CompletionWord.At("volume ", 7).Candidates());

        var audio = ConsoleMenu.Build(new(false), session.Status(), true, false)[1].Items!.Single(i => i.Id == nameof(UiText.AudioMenu));
        Assert.Equal("Audio (90%)", audio.Text);
        Assert.Equal("&Mute\tCtrl+M", ConsoleMenu.Caption(audio.Items!.Single(i => i.Id == "mute")));
        Assert.Contains(audio.Items!, i => i.Id == "volume 75" && i.Radio && !i.Checked);
        Assert.Contains(audio.Items!, i => i.Id == "custom-audio" && i.Checked && !i.Enabled);
        Assert.Equal(["volume edit", "mute", "-", "volume 100", "volume 75", "volume 50", "volume 25", "custom-audio", "-", "volume reset"],
            audio.Items!.Select(i => i.Id));
        Assert.True((await Run("volume -10")).Success); Assert.Equal(80, mixer.MasterVolume);

        Assert.True((await Run("volume +9223372036854775807")).Success);
        Assert.Equal(100, mixer.MasterVolume);
        Assert.True((await Run("volume 0")).Success); Assert.Equal((0, false), (mixer.MasterVolume, mixer.Muted));
        Assert.True((await Run("mute on")).Success); Assert.True((await Run("volume 0")).Success);
        Assert.Equal((0, true), (mixer.MasterVolume, mixer.Muted));
        settings.MasterAudio.SubmitLiveVolume(37); settings.MasterAudio.FlushPendingSave(1);
        Assert.Equal((37, false), (performance.MasterVolume, performance.Muted));
        long version = performance.AudioVersion; int beforeReset = writes;
        settings.MasterAudio.SubmitLiveVolume(15);
        var reset = await Run("settings reset");
        Assert.True(reset.Success);
        Assert.Contains("Master volume: 100% (default)", reset.Text, StringComparison.Ordinal);
        Assert.Contains("Mute: off (default)", reset.Text, StringComparison.Ordinal);
        Assert.Equal(UiText.PsDefault, settings.MasterVolume.Source);
        Assert.Equal(UiText.PsDefault, settings.Muted.Source);
        Assert.Equal((100, false), (mixer.MasterVolume, mixer.Muted));
        Assert.True((await Run("settings reset")).Success);
        settings.MasterAudio.FlushPendingSave(1000, force: true);
        Assert.Equal(beforeReset + 1, writes); Assert.Equal(version + 1, performance.AudioVersion);
        Assert.Equal((100, false), (performance.MasterVolume, performance.Muted));
    }

    [Fact]
    public async Task VolumeEditOpensWithADetachedSnapshotAndOnlyTheGameThreadAppliesPreviews()
    {
        string root = PerformanceSettingsTests.Scratch();
        var settings = PerformanceSettingsTests.Load(root);
        using var recording = new PerformanceRecording(root, () => "test", () => default, () => [], TimeProvider.System);
        var performance = new PerformanceCommands(settings, recording, () => [], _ => { }, () => 1, false, () => { });
        using var vm = new LmVm(new MemoryScriptSource());
        var queue = new DebugCommandQueue { Locale = new(false) };
        using var session = new DebugSession(vm, queue, new()) { Player = new Host(performance) };
        Assert.False(session.Command("volume edit").Success);
        Assert.True(session.Command("volume 50").Success); Assert.True(session.Command("mute on").Success);
        AudioDialogSnapshot? opened = null;
        performance.OpenAudioDialog = snapshot => opened = snapshot;
        var reply = queue.Submit("volume EDIT"); Assert.Null(opened);
        session.RunPending(); Assert.Equal(new DebugReply(true, "Opened Audio Settings."), await reply);
        Assert.NotNull(opened); Assert.NotNull(opened.SubmitLiveVolume);
        Assert.Equal((50, true, 2L), (opened.Volume, opened.Muted, opened.Version));
        opened.SubmitLiveVolume(71, false);
        Assert.Equal((50, true), (performance.MasterVolume, performance.Muted));
        settings.MasterAudio.FlushPendingSave(0);
        Assert.Equal((71, false, 3L), (performance.MasterVolume, performance.Muted, performance.AudioVersion));
        Assert.Equal((50, true, 2L), (opened.Volume, opened.Muted, opened.Version));
        queue.Locale.Chinese = true;
        Assert.Equal(new DebugReply(true, "已打开声音设置。"), session.Command("volume edit"));
        Assert.Equal((71, false, 3L), (opened.Volume, opened.Muted, opened.Version));
        Assert.Equal(50, PerformanceSettingsTests.Load(root).MasterVolume.Value);
    }

    [Fact]
    public void MutedAudioMenuKeepsAllVolumePresetsEnabledAndUnchecked()
    {
        var player = ConsoleInteractionTests.ExamplePlayer(".") with { MasterVolume = 50, Muted = true };
        var status = new DebugStatus(VmState.Running, null, player, new(LogLevel.Info), LogLevel.Info, LogLevel.Info,
            false, "en", true, null);
        var audio = ConsoleMenu.Build(new(false), status, true, false)[1].Items!.Single(i => i.Id == nameof(UiText.AudioMenu));
        Assert.Equal("Audio (muted)", audio.Text);
        Assert.True(audio.Items!.Single(i => i.Id == "mute").Checked);
        Assert.True(audio.Items!.Single(i => i.Id == "volume reset").Enabled);
        Assert.DoesNotContain(audio.Items!, i => i.Id == "custom-audio");
        foreach (int preset in new[] { 100, 75, 50, 25 })
        {
            var item = audio.Items!.Single(i => i.Id == $"volume {preset}");
            Assert.True(item.Enabled); Assert.False(item.Checked);
        }
    }

    [Fact]
    public void MuteShortcutConsumesOnlyCtrlMWhenAllowed()
    {
        int toggles = 0; bool swallow = false;
        const int m = (int)KeyboardKey.M, ctrl = (int)KeyboardKey.LeftControl, other = (int)KeyboardKey.F11;
        var input = LocalizationOverlay.EmptyInput with
        {
            PressedKeys = [m], DownKeys = [ctrl, m], Text = "m"
        };
        var allowed = Filter(input);
        Assert.True(allowed.Handled); Assert.True(swallow); Assert.Empty(allowed.Input.PressedKeys);
        Assert.Equal([ctrl], allowed.Input.DownKeys); Assert.Equal("", allowed.Input.Text);
        var held = Filter(input with { PressedKeys = [other, m], DownKeys = [other, m], ReleasedKeys = [ctrl], Text = "x" }, false);
        Assert.False(held.Handled); Assert.True(swallow); Assert.Equal("x", held.Input.Text);
        Assert.Equal([other], held.Input.DownKeys); Assert.Equal([other], held.Input.PressedKeys); Assert.Equal([ctrl], held.Input.ReleasedKeys);
        Assert.Empty(Filter(input with { PressedKeys = [], DownKeys = [m], Text = "" }).Input.DownKeys);
        var release = Filter(LocalizationOverlay.EmptyInput with { ReleasedKeys = [m, other] });
        Assert.Equal([other], release.Input.ReleasedKeys); Assert.False(swallow);
        var plain = input with { DownKeys = [m] }; Assert.Same(plain, Filter(plain).Input);
        var blockedInput = input with { PressedKeys = [m, other] };
        Assert.Same(blockedInput, Filter(blockedInput, false).Input);
        var alt = input with { DownKeys = [ctrl, m, (int)KeyboardKey.LeftAlt] }; Assert.Same(alt, Filter(alt).Input);
        Assert.Equal(1, toggles);
        var tap = Filter(input with { ReleasedKeys = [m], DownKeys = [ctrl] });
        Assert.Empty(tap.Input.ReleasedKeys); Assert.False(swallow); Assert.Equal(2, toggles);
        Assert.Contains("Ctrl+M", LocalizationPlayerOptions.Shortcuts, StringComparison.Ordinal);

        (PlayerInput Input, bool Handled) Filter(PlayerInput frame, bool allow = true) =>
            PlayerWindow.ApplyMuteShortcut(frame, allow, () => toggles++, ref swallow);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void OnlyVisibleAudioDemoLoadsAndTogglesGlobalPreferences(bool hidden, bool noAudio)
    {
        string root = PerformanceSettingsTests.Scratch();
        string path = Path.Combine(root, "settings.json");
        const string initial = """{"version":1,"masterVolume":35,"muted":true,"frameCap":30,"future":42}""";
        File.WriteAllText(path, initial);
        using var mixer = new AudioMixer();
        var toggle = DemoApplication.ConfigureAudio(mixer, hidden, noAudio, root);
        Assert.Equal(initial, File.ReadAllText(path));
        if (hidden || noAudio)
        {
            Assert.Null(toggle); Assert.Equal((100, false), (mixer.MasterVolume, mixer.Muted));
            return;
        }
        Assert.NotNull(toggle); Assert.Equal((35, true), (mixer.MasterVolume, mixer.Muted));
        mixer.Play("demo", new(48000, 1, [1f]), new(Loop: true));
        var frame = new float[2]; mixer.Render(frame); Assert.Equal([0f, 0f], frame);
        bool swallow = false;
        var shortcut = LocalizationOverlay.EmptyInput with { PressedKeys = [(int)KeyboardKey.M], DownKeys = [(int)KeyboardKey.RightControl] };
        Assert.True(PlayerWindow.ApplyMuteShortcut(shortcut, true, toggle, ref swallow).Handled);
        Assert.Equal((35, false), (mixer.MasterVolume, mixer.Muted));
        var saved = PerformanceSettingsTests.Load(root);
        Assert.Equal((35, false, 30), (saved.MasterVolume.Value, saved.Muted.Value, saved.FrameCap.Value));
        Assert.Equal(42, (int)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!["future"]!);
    }

    [Fact]
    public void StartupShortcutHintGateAllowsOnlyOrdinaryPresentedInteraction()
    {
        var ordinary = new GameOptions("game");
        bool Show(GameOptions options, bool presented = true, bool shown = false, bool toast = false, bool panel = false, bool dialog = false,
            bool path = false, DebugCommandQueue? offscreen = null) => GameApplication.ShouldShowStartupShortcutHint(options, presented, shown, toast, panel, dialog, path, offscreen);

        Assert.True(Show(ordinary));
        Assert.False(Show(ordinary with { Hidden = true }));
        Assert.False(Show(ordinary with { AutoClick = true }));
        Assert.False(Show(ordinary with { Frames = 3 }));
        Assert.False(Show(ordinary with { Scenario = "scenario.json" }));
        Assert.False(Show(ordinary with { VirtualTime = true }));
        Assert.False(Show(ordinary with { DebugConsole = true }));
        Assert.False(Show(ordinary, offscreen: new DebugCommandQueue()));
        Assert.False(Show(ordinary, toast: true)); Assert.False(Show(ordinary, panel: true)); Assert.False(Show(ordinary, dialog: true));
        Assert.False(Show(ordinary, path: true)); Assert.False(Show(ordinary, shown: true)); Assert.False(Show(ordinary, presented: false));
    }

    internal sealed class Host(PerformanceCommands performance) : IDebugPlayer
    {
        public DebugPlayerStatus Status() => ConsoleInteractionTests.ExamplePlayer(".") with
        {
            MasterVolume = performance.MasterVolume, Muted = performance.Muted, AudioVersion = performance.AudioVersion
        };
        public IEnumerable<string> Candidates(string command) => [];
        public string Execute(CommandSpec command, string? argument, ConsoleLocale ui, string? operand = null) =>
            performance.Execute(command, argument?.ToLowerInvariant(), operand, ui);
    }
}
