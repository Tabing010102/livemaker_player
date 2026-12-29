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
        var performance = new PerformanceCommands(settings, recording, () => PerformanceSettingsTests.Example(settings.Budgets), _ => { }, () => 1, false, () => { }, mixer);
        using var vm = new LmVm(new MemoryScriptSource());
        var queue = new DebugCommandQueue { Locale = new(false) };
        using var session = new DebugSession(vm, queue, new()) { Player = new Host(performance) };

        async Task<DebugReply> Run(string command)
        {
            var result = queue.Submit(command); Assert.False(result.IsCompleted);
            session.RunPending(); return await result;
        }

        Assert.Equal("Volume: 100%", (await Run("volume")).Text);
        Assert.True((await Run("mute on")).Success);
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
        Assert.Equal(["0", "25", "50", "75", "100", "+10", "-10", "reset"], CompletionWord.At("volume ", 7).Candidates());

        var audio = ConsoleMenu.Build(new(false), session.Status(), true, false)[1].Items!.Single(i => i.Id == nameof(UiText.AudioMenu));
        Assert.Equal("Audio (90%)", audio.Text);
        Assert.Equal("&Mute\tCtrl+M", ConsoleMenu.Caption(audio.Items!.Single(i => i.Id == "mute")));
        Assert.Contains(audio.Items!, i => i.Id == "volume 75" && i.Radio && !i.Checked);
        Assert.Contains(audio.Items!, i => i.Id == "custom-audio" && i.Checked && !i.Enabled);
        Assert.Equal(1, audio.Items!.Count(i => i.Text.Contains("&", StringComparison.Ordinal)));

        Assert.True((await Run("volume +9223372036854775807")).Success);
        Assert.Equal(100, mixer.MasterVolume);
        var reset = await Run("settings reset");
        Assert.True(reset.Success);
        Assert.Contains("Master volume: 100% (default)", reset.Text, StringComparison.Ordinal);
        Assert.Contains("Mute: off (default)", reset.Text, StringComparison.Ordinal);
        Assert.Equal(UiText.PsDefault, settings.MasterVolume.Source);
        Assert.Equal(UiText.PsDefault, settings.Muted.Source);
        Assert.Equal((100, false), (mixer.MasterVolume, mixer.Muted));
    }

    [Fact]
    public void MutedAudioMenuKeepsAllVolumePresetsEnabledAndUnchecked()
    {
        var player = ConsoleInteractionTests.ExamplePlayer(".") with { MasterVolume = 50, Muted = true };
        var status = new DebugStatus(VmState.Running, null, player, new(LogLevel.Info), LogLevel.Info, LogLevel.Info,
            false, "en", true, null);
        var audio = ConsoleMenu.Build(new(false), status, true, false)[1].Items!.Single(i => i.Id == nameof(UiText.AudioMenu));
        Assert.Equal("Audio (muted)", audio.Text);
        foreach (int preset in new[] { 100, 75, 50, 25 })
        {
            var item = audio.Items!.Single(i => i.Id == $"volume {preset}");
            Assert.True(item.Enabled); Assert.False(item.Checked);
        }
    }

    [Fact]
    public void MuteShortcutConsumesOnlyCtrlMWhenAllowed()
    {
        int toggles = 0;
        var input = LocalizationOverlay.EmptyInput with
        {
            PressedKeys = [(int)KeyboardKey.M], DownKeys = [(int)KeyboardKey.LeftControl], Text = "m"
        };
        var allowed = PlayerWindow.ApplyMuteShortcut(input, true, () => toggles++);
        Assert.True(allowed.Handled); Assert.Equal(1, toggles); Assert.Empty(allowed.Input.PressedKeys); Assert.DoesNotContain((int)KeyboardKey.M, allowed.Input.DownKeys); Assert.Contains((int)KeyboardKey.LeftControl, allowed.Input.DownKeys); Assert.Equal("", allowed.Input.Text);

        var blockedInput = input with { PressedKeys = [(int)KeyboardKey.M, (int)KeyboardKey.F11] };
        var blocked = PlayerWindow.ApplyMuteShortcut(blockedInput, false, () => toggles++);
        Assert.False(blocked.Handled); Assert.Equal(1, toggles); Assert.Contains((int)KeyboardKey.F11, blocked.Input.PressedKeys);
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

    private sealed class Host(PerformanceCommands performance) : IDebugPlayer
    {
        public DebugPlayerStatus Status() => ConsoleInteractionTests.ExamplePlayer(".") with
        {
            MasterVolume = performance.MasterVolume, Muted = performance.Muted
        };
        public IEnumerable<string> Candidates(string command) => [];
        public string Execute(CommandSpec command, string? argument, ConsoleLocale ui, string? operand = null) =>
            performance.Execute(command, argument?.ToLowerInvariant(), operand, ui);
    }
}
