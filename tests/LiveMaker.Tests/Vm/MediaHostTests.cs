using System.Buffers.Binary;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Text;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class MediaHostTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, .0281171)]  // half-amplitude PCM attenuated by 25 dB
    [InlineData(800, .1581139)]  // -10 dB
    [InlineData(1000, .5)]
    public void SoundPropertyAppliesNativeAttenuationToPcm(int volume, double expected)
    {
        using var host = new MixerAudioHost(new()); using var vm = new LmVm(new MemoryScriptSource(), audio: host);
        vm.Scene.Create("voice", SceneObjectKind.Sound);
        host.LoadClip("voice", new(48000, 1, new float[] { .5f, .5f })); host.Play("voice", true, 0);
        vm.SetProperty("voice", PropertyType.PR_VOLUME, volume);
        float[] frame = new float[2]; host.Mixer.Render(frame);
        Assert.Equal(volume, vm.GetProperty("voice", PropertyType.PR_VOLUME).AsInt());
        Assert.All(frame, sample => Assert.Equal(expected, sample, 6));
    }
    [Fact]
    public void FourSecondMovieStopReleasesSoundNameAndFadesTheOriginalVoiceFromItsCurrentGain()
    {
        using var audio = new MixerAudioHost(new AudioMixer(1000));
        var scripts = new MemoryScriptSource();
        scripts.Add("stop.lsb", Script(Command(CommandType.MovieStop, ("Target", ExpressionParser.Parse("\"BGM\"")), ("Time", ExpressionParser.Parse("4000"))),
            Calc("SetProp(\"BGM\",28,1000)"), Wait("TRUE", 10000)));
        using var vm = new LmVm(scripts, audio: audio);
        var old = vm.Scene.Create("BGM", SceneObjectKind.Sound);
        audio.LoadClip("BGM", new(1000, 1, [1f, 1f])); audio.Play("BGM", true, 0);
        vm.SetProperty("BGM", PropertyType.PR_VOLUME, 800);
        var before = new float[2]; audio.Mixer.Render(before);
        vm.Start("stop.lsb"); vm.Update(0);
        Assert.Null(vm.Scene.Find("BGM")); Assert.Same(old, vm.Scene.Find("\x01SCRAP_BGM"));
        // A new, silent voice of the same name coexists with the original and survives its deadline.
        var next = vm.Scene.Create("BGM", SceneObjectKind.Sound);
        audio.LoadClip("BGM", AudioClip.Silence(1000, 2)); audio.Play("BGM", true, 0);
        float[] samples = new float[8002]; audio.Mixer.Render(samples);
        Assert.Equal(before[0], samples[0]);
        for (int ms = 1; ms <= 4000; ms++) Assert.True(samples[2 * ms] < samples[2 * ms - 2]);
        // -10 dB initially; the native PCM fade traverses half the distance to -100 dB then stops.
        Assert.Equal(Math.Pow(10, -32.5 / 20), samples[4000], 6);
        Assert.Equal(0, samples[8000]); vm.Update(4000);
        Assert.Null(vm.Scene.Find(old.Name)); Assert.Same(next, vm.Scene.Find("BGM")); Assert.True(audio.GetPlayback("BGM").Playing);
    }

    [Fact]
    public void NativeInteropSoundResumesTheRecordedCursorBeforeAnyScriptUpdate()
    {
        string? kit = Environment.GetEnvironmentVariable("LM_STEP4B_NATIVE_KIT");
        if (string.IsNullOrEmpty(kit)) Assert.Skip("Set LM_STEP4B_NATIVE_KIT to the returned 73566ba kit.");
        string input = Path.Combine(kit, "results/steps/interop/20261121-164646820/native/saves/save.dat");
        string saves = TestArtifacts.DirectoryFor("native-audio-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.Copy(input, Path.Combine(saves, "save.dat"));
            using var files = GameFileSystem.Open(Path.Combine(kit, "loose"), saveDirectory: saves);
            using var vm = LmVm.FromGame(files);
            var slot = SaveDataCodec.ReadGame(vm.Saves!.File.Entries.Single(e => e.Name == "GAMESAVEDATA24").Data!, new());
            var sound = slot.Record("Scene").Records("NonVisualComponents").Single(c => c.Text("Name") == "save_audio");
            int index = sound.Get<int>("Index"); Assert.True(index > 0);
            Assert.True(vm.LoadGame(24)); Assert.True(vm.GetProperty("save_audio", PropertyType.PR_PLAYING).AsBool());
            Assert.Equal(index, vm.GetProperty("save_audio", PropertyType.PR_INDEX).AsInt());
            vm.Update(50); Assert.Equal(index + 50, vm.GetProperty("save_audio", PropertyType.PR_INDEX).AsInt());
        }
        finally { Directory.Delete(saves, true); }
    }

    internal static byte[] ConstantWave()
    {
        byte[] wave = new byte[44 + 8000];
        "RIFF"u8.CopyTo(wave); BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), wave.Length - 8);
        "WAVEfmt "u8.CopyTo(wave.AsSpan(8)); BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16);
        wave[20] = 1; wave[22] = 1; BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), 8000);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), 8000); wave[32] = 1; wave[34] = 8;
        "data"u8.CopyTo(wave.AsSpan(36)); BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), 8000);
        wave.AsSpan(44).Fill(192);
        return wave;
    }

    [Fact]
    public void MixerHostUsesMillisecondsForSeekPauseRepeatAndFade()
    {
        using var host = new MixerAudioHost(new AudioMixer(), virtualClock: true);
        host.Load("voice", "test.wav", ConstantWave(), 0); host.Play("VOICE", false, 0, 100);
        host.Update(250); Assert.Equal(1000, host.GetPlayback("Voice").DurationMs); Assert.Equal(250, host.GetPlayback("voice").PositionMs);
        host.SetPaused("voice", true, 250); host.Update(1000); Assert.Equal(250, host.GetPlayback("voice").PositionMs);
        host.Seek("voice", 800, 1000); host.SetRepeat("voice", true, 200); host.SetPaused("voice", false, 1000);
        host.Update(1300); Assert.Equal(300, host.GetPlayback("voice").PositionMs);
        host.SetVolume("voice", .25, -1); Assert.Equal(.25f, host.Mixer.GetState("VOICE")!.Volume);
        host.FadeOut("voice", 100); host.Update(1350); Assert.True(host.GetPlayback("voice").Playing);
        host.Update(1400); Assert.False(host.GetPlayback("voice").Playing);
    }

    [Fact]
    public void LayoutUsesResolvedGlyphsOnceAndAgreesWithVmCaret()
    {
        using var files = GameFileSystem.Open(TestResources.FixturesDirectory);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        var measure = new VmTextMeasurer(fonts, new GameMediaCache(files, LmEncoding.Cp932));
        var word = new TpWord();
        word.Decorators.Add(new() { Unknown2 = uint.MaxValue, Unknown3 = uint.MaxValue, Unknown4 = 32,
            Unknown7 = 2, Unknown8 = Str("MS Gothic"), Ruby = Str("にほん"), Unknown10 = 1, Unknown11 = 0 });
        word.Glyphs.Add(new CharacterGlyph(Str("日")) { TextSpeed = 50 });
        word.Glyphs.Add(new CharacterGlyph(Str("本")) { TextSpeed = 50 });
        word.Glyphs.Add(new VariableGlyph { Expression = Str("counter = counter + 1") });
        word.Glyphs.Add(new ReturnGlyph(TextBreak.Page));
        word.Glyphs.Add(new CharacterGlyph(Str("次")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Variable("counter", OperandType.Integer, VariableScope.Global, "0"), ExecutionTests.Text(word, true)));
        var vm = new LmVm(scripts, textMeasurer: measure);
        var message = vm.Scene.Create("message", SceneObjectKind.Message);
        message.Set(PropertyType.PR_WIDTH, 200); message.Set(PropertyType.PR_FONTCOLOR, 0xffffff);
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        var initial = measure.Layout(message);
        Assert.Equal(3, initial.RevealCount);
        Assert.Equal(1, initial.VisibleCount(message.TextPlayback!.GlyphIndex));
        vm.Update(100);
        var layout = measure.Layout(message); Assert.Equal(3, layout.RevealCount);
        Assert.Same(initial, layout);
        Assert.Contains(layout.Elements, e => e.IsRuby);
        Assert.Equal(32, layout.Elements.First(e => !e.IsRuby).Style!.Size);
        Assert.Equal((int)MathF.Round(layout.GetCursor(3).X), vm.GetProperty("message", PropertyType.PR_CARETX).AsInt());
        Assert.Same(layout, measure.Layout(message)); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("counter").AsInt());
        vm.AdvanceText(message); vm.Update(101); Assert.Equal("次", message.TextPlayback!.VisibleText);
        Assert.Equal(1, measure.Layout(message).RevealCount);
    }
}
