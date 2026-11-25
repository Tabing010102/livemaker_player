using LiveMaker.Core.Archive;
using LiveMaker.Media.Audio;
using LiveMaker.Tests.Archive;

namespace LiveMaker.Tests.Audio;

public sealed class MidiBankPreparationTests
{
    [Theory]
    [InlineData("archive")]
    [InlineData("loose")]
    [InlineData("translation-files")]
    [InlineData("translation-override")]
    public void PrewarmRecognizesNamesAcrossTheMountedLayers(string layer)
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        if (layer == "archive")
        {
            using var writer = new VfWriter(Path.Combine(game, "Game.dat")); writer.Add("music\\intro.MiD", []); writer.Write();
        }
        using var files = GameFileSystem.Open(game, "fr", translationsDirectory: temp.File("external"));
        if (layer == "translation-override") files.SetTranslationOverride("music/intro.MIDI", []);
        if (layer is "loose" or "translation-files")
        {
            string dir = Directory.CreateDirectory(Path.Combine(layer == "loose" ? game : files.TranslationFilesDirectory!, "music")).FullName;
            File.WriteAllBytes(Path.Combine(dir, "intro.MiDi"), []);
        }
        Assert.True(MidiBank.ShouldPrewarm(new("auto"), files)); Assert.True(MidiBank.ShouldPrewarm(new("system"), files));
    }

    [Fact]
    public void NoNamedMidiDefersAutoAndSystemButPreservesExplicitChoices()
    {
        using var temp = new ArchiveTemporaryDirectory();
        File.WriteAllBytes(temp.File("track.mid.bak"), []);
        using var files = GameFileSystem.Open(temp.Path);
        Assert.False(MidiBank.ShouldPrewarm(new(), files));
        Assert.False(MidiBank.ShouldPrewarm(new("system", "ignored.sf2"), files));
        Assert.True(MidiBank.ShouldPrewarm(new("auto", "user.sf2"), files));
        Assert.True(MidiBank.ShouldPrewarm(new("selected.dls"), files));
        Assert.True(MidiBank.ShouldPrewarm(new("none"), files)); // the disabled-bank diagnostic still runs at startup
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnexpectedMidiOrUnfinishedPrewarmPublishesTheFirstNoteAtFrameZero(bool prewarm)
    {
        var timeout = TimeSpan.FromSeconds(5); var cancel = TestContext.Current.CancellationToken;
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var font = DlsSoundFontTests.SyntheticFont(); int loads = 0;
        var bank = MidiBank.Prepare(() =>
        {
            Interlocked.Increment(ref loads); entered.Set();
            if (!release.Wait(timeout, cancel)) throw new TimeoutException();
            return font;
        }, prewarm);
        using var host = new MixerAudioHost(new(), false, bank);
        host.Load("effect", "no-midi.mid", new byte[] { 1 }, 0);
        if (prewarm) Assert.True(entered.Wait(timeout, cancel)); else Assert.False(entered.IsSet);

        byte[] midi = [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 1, 224, .. "MTrk"u8, 0, 0, 0, 13,
            0, 0x90, 60, 100, 0x83, 0x60, 0x80, 60, 0, 0, 0xff, 0x2f, 0];
        var pcm = new float[ProgressiveAudio.BlockFrames * 2];
        var play = Task.Run(() => { host.Load("song", "mem:unexpected.bin", midi, 0); host.Play("song", false, 0); }, cancel);
        try
        {
            Assert.True(entered.Wait(timeout, cancel)); host.Mixer.Render(pcm); // device continues to service callbacks
            Assert.Null(host.Mixer.GetState("SONG")); Assert.False(play.IsCompleted);
        }
        finally { release.Set(); }
        await play.WaitAsync(timeout, cancel);
        Assert.Equal(0, host.GetPlayback("song").PositionMs); host.Mixer.Render(pcm);
        using var reference = new AudioMixer(); reference.Play("song", MidiDecoder.DecodeWithSoundFont(midi, font, out _));
        var expected = new float[pcm.Length]; reference.Render(expected);
        Assert.Contains(expected, s => Math.Abs(s) > .001f); Assert.Equal(expected, pcm); Assert.Equal(0, host.Mixer.UnderrunFrames);
        midi[24]++; host.Load("second", "next.mid", midi, 0); Assert.Equal(1, loads);
    }
}
