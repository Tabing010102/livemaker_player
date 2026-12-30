using LiveMaker.Core.Host;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Video;
using LiveMaker.Tests.TestSupport;
using LiveMaker.Tests.Vm;

namespace LiveMaker.Tests.Audio;

public sealed class MasterAudioIntegrationTests
{
    [Theory]
    [InlineData("constant.wav")]
    [InlineData("学校のチャイム.ogg")]
    [InlineData("note.mid")]
    [InlineData("tone.mp3")]
    [InlineData("tone.wma")]
    [InlineData("movie.avi")]
    public async Task DecodedPcmScalesExactlyFromTheFirstFrame(string name)
    {
        byte[] bytes = name switch
        {
            "constant.wav" => MediaHostTests.ConstantWave(),
            "note.mid" => MidiSeekTests.Midi([0, 0x90, 60, 100, 0x87, 0x40, 0x80, 60, 0, 0, 0xff, 0x2f, 0]),
            "学校のチャイム.ogg" => File.ReadAllBytes(Directory.GetFiles(TestResources.OfficialDirectory, name, SearchOption.AllDirectories).Single()),
            _ => File.ReadAllBytes(Path.Combine(TestResources.RequireEnvironmentDirectory("LM_TEST_MEDIA"), name))
        };
        var backend = name is "tone.mp3" or "tone.wma" or "movie.avi" ? ExternalMediaTests.RequireBackend() : null;
        var full = await Render(100, false);
        Assert.InRange(full.Max(Math.Abs), .00001f, .99999f);
        foreach (int volume in new[] { 50, 25, 0 })
            Assert.Equal(full.Select(s => s * (volume / 100f)), await Render(volume, false));
        Assert.All(await Render(75, true), s => Assert.Equal(0, s));

        async Task<float[]> Render(int volume, bool muted)
        {
            using var audio = new MixerAudioHost(new(), false, new(() => DlsSoundFontTests.SyntheticFont()), external: backend);
            using var movie = name == "movie.avi" ? new FfmpegVideoHost(backend!, audio) : null;
            IAudioHost host = movie is null ? audio : movie;
            audio.Mixer.SetMasterAudio(volume, muted);
            host.Load("v", name, bytes, 0); host.Play("v", false, 0);
            string voice = Assert.Single(audio.Mixer.CaptureVoices()).Name;
            Assert.True(await audio.Mixer.WaitForBufferAsync(voice, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(10)));
            var pcm = new float[48000]; audio.Mixer.Render(pcm);
            Assert.Equal(500, host.GetPlayback("v").PositionMs); Assert.Equal(0, audio.Mixer.UnderrunFrames);
            return pcm;
        }
    }
}
