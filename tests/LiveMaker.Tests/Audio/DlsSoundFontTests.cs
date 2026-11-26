using System.Diagnostics;
using System.Text;
using LiveMaker.Media.Audio;
using LiveMaker.Tests.TestSupport;
using MeltySynth;

namespace LiveMaker.Tests.Audio;

public sealed class DlsSoundFontTests
{
    [Fact]
    public void RegionSampleOverridesWaveAndLevel2OverridesLevel1()
    {
        using var input = new MemoryStream(Fixture());
        var font = DlsSoundFont.Load(input, out var info);
        Assert.Single(info.Instruments); Assert.Equal(1, info.Waves);
        var region = font.Instruments[0].Regions[0];
        Assert.Equal(60, region.Sample.OriginalPitch);
        Assert.Equal(10, region.FineTune);
        Assert.Equal(100, region.SampleEndLoop - region.SampleStartLoop);
        Assert.InRange(region.InitialAttenuation, 59.9f, 60.1f); // -24 dB / Melty's 0.4
        Assert.InRange(region.Pan, 24.9f, 25.1f);
        Assert.InRange(region.SustainVolumeEnvelope, 5.9f, 6.1f); // linear 50% -> 6.02 dB
        var synth = MidiSynthesis.Create(font); synth.NoteOn(0, 60, 127);
        var pcm = new float[48000]; synth.RenderInterleaved(pcm);
        Assert.InRange(pcm.Max(Math.Abs), .001f, .1f);
        synth.NoteOffAll(false); synth.RenderInterleaved(pcm); synth.RenderInterleaved(pcm);
        Assert.InRange(pcm.Max(Math.Abs), 0, 1e-5f);
    }

    [Fact]
    public void MalformedWavePoolAndTruncationAreRejected()
    {
        byte[] valid = Fixture();
        Assert.Throws<InvalidDataException>(() => DlsSoundFont.Load(new MemoryStream(valid[..^1]), out _));
        int table = valid.AsSpan().IndexOf("ptbl"u8);
        valid[table + 16] = 1;
        Assert.Throws<InvalidDataException>(() => DlsSoundFont.Load(new MemoryStream(valid), out _));
    }

    [Fact]
    public void DiscoveryIsStableAndExplicitModesOverrideEnvironmentChoice()
    {
        string root = Path.GetFullPath(Path.Combine(TestArtifacts.DirectoryFor("midi-discovery"), Guid.NewGuid().ToString("N")));
        string player = Path.Combine(root, "player"), game = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(player, "soundfonts")); Directory.CreateDirectory(Path.Combine(game, "soundfonts"));
        string[] paths = [Path.Combine(root, "user.sf2"), Path.Combine(player, "soundfonts", "a.sf2"), Path.Combine(player, "soundfonts", "z.sf2"),
            Path.Combine(game, "soundfonts", "g.sf2"), Path.Combine(game, "loose.SF2"), Path.Combine(root, "gm.dls")];
        foreach (string path in paths) File.WriteAllBytes(path, []);
        var options = new MidiBankOptions("auto", paths[0], player, game);
        Assert.Equal(paths, MidiBank.Candidates(options, paths[^1]).Select(c => c.Path));
        Assert.Empty(MidiBank.Candidates(options with { Mode = "none" }, paths[^1]));
        Assert.Equal(paths[^1], Assert.Single(MidiBank.Candidates(options with { Mode = "system" }, paths[^1])).Path);
        Assert.Equal(paths[0], Assert.Single(MidiBank.Candidates(options with { Mode = paths[0] }, paths[^1])).Path);
        var messages = new List<string>();
        Assert.Null(MidiBank.Load(options with { Mode = "none" }, messages.Add).Font);
        Assert.Single(messages); Assert.Contains("silent", messages[0], StringComparison.Ordinal);
        messages.Clear();
        Assert.Null(MidiBank.Load(options with { Mode = paths[0] }, messages.Add).Font);
        Assert.Single(messages, m => m.StartsWith("MIDI is silent:", StringComparison.Ordinal));
    }

    [Fact]
    public void SystemDlsContainsGmProgramsAndDrumsAndRendersNonSilentNotes()
    {
        string? path = MidiBank.SystemDlsPath;
        if (path is null || !File.Exists(path)) Assert.Skip("No system DLS bank is installed.");
        long allocated = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.StartNew();
        using var stream = File.OpenRead(path);
        var font = DlsSoundFont.Load(stream, out var info);
        double milliseconds = watch.Elapsed.TotalMilliseconds;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.Equal(Enumerable.Range(0, 128), info.Instruments.Where(i => !i.Percussion && i.Bank == 0).Select(i => i.Program).Order());
        Assert.Contains(info.Instruments, i => i.Percussion && i.Program == 0);
        Assert.DoesNotContain(info.Approximations, a => a.StartsWith("Unmapped", StringComparison.Ordinal));
        Assert.InRange(milliseconds, 0, 10000); Assert.InRange(bytes, 1, 128 * 1024 * 1024);
        var levels = new List<string>();
        foreach (int program in new[] { 0, 16, 40, 48, 73, 80, 127 })
        {
            var synth = MidiSynthesis.Create(font); synth.ProcessMidiMessage(0, 0xc0, program, 0); synth.NoteOn(0, 60, 100);
            var pcm = new float[48000]; synth.RenderInterleaved(pcm);
            double rms = Math.Sqrt(pcm.Average(s => (double)s * s));
            Assert.InRange(rms, .00001, .8);
            Assert.All(pcm, s => Assert.True(float.IsFinite(s)));
            levels.Add(FormattableString.Invariant($"program={program} peak={pcm.Max(Math.Abs):F6} rms={rms:F6}"));
        }
        var drums = MidiSynthesis.Create(font); drums.NoteOn(9, 38, 110); var drum = new float[24000]; drums.RenderInterleaved(drum);
        Assert.True(drum.Max(Math.Abs) > .001);
        File.WriteAllLines(Path.Combine(TestArtifacts.DirectoryFor("midi-system"), "conversion.txt"),
            [FormattableString.Invariant($"source={path} instruments={info.Instruments.Count} regions={info.Regions} waves={info.Waves} sf2Bytes={info.SoundFontBytes} elapsedMs={milliseconds:F3} allocatedBytes={bytes}"), .. levels, .. info.Approximations]);
    }

    internal static SoundFont SyntheticFont() => DlsSoundFont.Load(new MemoryStream(Fixture()), out _);

    [Fact]
    public void SystemBankRendersSampleBgmAtFiniteMixableLevels()
    {
        string root = TestResources.SampleExtractDirectory;
        if (MidiBank.SystemDlsPath is not { } system || !File.Exists(system)) Assert.Skip("No system DLS bank is installed.");
        var bank = MidiBank.Load(new("system"));
        Assert.NotNull(bank.Font); Assert.Equal("system-dls", bank.Source);
        var levels = new List<string>();
        foreach (string name in new[] { "DS-ba04.mid", "bgm_mysterious_fountain_in_Am.mid" })
        {
            string path = Directory.GetFiles(root, name, SearchOption.AllDirectories).Single();
            using var input = File.OpenRead(path);
            var seq = new MidiFileSequencer(MidiSynthesis.Create(bank.Font)); seq.Play(new MidiFile(input), false);
            var pcm = new float[48000 * 2 * 10]; seq.RenderInterleaved(pcm);
            double rms = Math.Sqrt(pcm.Average(s => (double)s * s)); float peak = pcm.Max(Math.Abs);
            Assert.InRange(rms, .0001, .5); Assert.InRange(peak, .001f, 1f);
            levels.Add(FormattableString.Invariant($"{name}: peak={peak:F6}, rms={rms:F6}, clipped={pcm.Count(s => Math.Abs(s) >= 1)}"));
        }
        string ogg = Directory.GetFiles(root, "DS-ba12o.ogg", SearchOption.AllDirectories).Single();
        var clip = AudioDecoder.Decode(File.ReadAllBytes(ogg)); using var mixer = new AudioMixer(); mixer.Play("ogg", clip);
        var samples = new float[48000 * 2 * 10]; mixer.Render(samples);
        levels.Add(FormattableString.Invariant($"DS-ba12o.ogg: peak={samples.Max(Math.Abs):F6}, rms={Math.Sqrt(samples.Average(s => (double)s * s)):F6}"));
        File.WriteAllLines(Path.Combine(TestArtifacts.DirectoryFor("midi-system"), "sample-levels.txt"), levels);
    }
    internal static byte[] Fixture()
    {
        static byte[] Data(Action<BinaryWriter> write) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); write(w); return s.ToArray(); }
        static byte[] Chunk(string id, byte[] b) => Data(w => { w.Write(Encoding.ASCII.GetBytes(id)); w.Write(b.Length); w.Write(b); if ((b.Length & 1) != 0) w.Write((byte)0); });
        static byte[] List(string type, params byte[][] chunks) => Chunk("LIST", [.. Encoding.ASCII.GetBytes(type), .. chunks.SelectMany(c => c)]);
        static byte[] Wsmp(int note, short tune, int gain) => Chunk("wsmp", Data(w => { w.Write(20); w.Write((ushort)note); w.Write(tune); w.Write(gain * 65536); w.Write(0); w.Write(1); w.Write(16); w.Write(0); w.Write(0); w.Write(100); }));
        static byte[] Art(string id, params (ushort Destination, int Scale)[] connections) => Chunk(id, Data(w => { w.Write(8); w.Write(connections.Length); foreach (var c in connections) { w.Write(0); w.Write(c.Destination); w.Write((ushort)0); w.Write(c.Scale * 65536); } }));
        var wave = List("wave", Chunk("fmt ", Data(w => { w.Write((ushort)1); w.Write((ushort)1); w.Write(22050); w.Write(44100); w.Write((ushort)2); w.Write((ushort)16); })),
            Chunk("data", Data(w => { for (int i = 0; i < 200; i++) w.Write((short)(Math.Sin(i * Math.PI * 2 / 100) * 24000)); })), Wsmp(48, 0, 0));
        var region = List("rgn2", Chunk("rgnh", Data(w => { w.Write((ushort)0); w.Write((ushort)127); w.Write((ushort)0); w.Write((ushort)127); w.Write(0); })),
            Chunk("wlnk", new byte[12]), Wsmp(60, 10, -240), List("lart", Art("art1", (4, -250))),
            List("lar2", Art("art2", (4, 250), (0x20a, 500), (0x209, -6000))));
        var instrument = List("ins ", Chunk("insh", Data(w => { w.Write(1); w.Write(0); w.Write(0); })), List("lrgn", region));
        return Chunk("RIFF", [.. "DLS "u8, .. Chunk("colh", BitConverter.GetBytes(1)), .. List("lins", instrument),
            .. Chunk("ptbl", Data(w => { w.Write(8); w.Write(1); w.Write(0); })), .. List("wvpl", wave)]);
    }
}
