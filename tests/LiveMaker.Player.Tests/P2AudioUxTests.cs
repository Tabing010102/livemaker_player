using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Player.Diagnostics;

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

        Assert.Contains("Volume: 100%", (await Run("volume")).Text, StringComparison.Ordinal);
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
        Assert.True((await Run("settings reset")).Success);
        Assert.Equal((100, false), (mixer.MasterVolume, mixer.Muted));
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
