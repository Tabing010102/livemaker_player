using System.Runtime.CompilerServices;
using MeltySynth;

namespace LiveMaker.Media.Audio;

/// <summary>Bank-specific synthesis policy, shared by whole-file and progressive rendering.</summary>
public static class MidiSynthesis
{
    private sealed class DlsProfile;
    private static readonly ConditionalWeakTable<SoundFont, DlsProfile> DlsBanks = new();
    internal static void RegisterDls(SoundFont font) => DlsBanks.Add(font, new());
    public static Synthesizer Create(SoundFont font, int sampleRate = 48000) => new(font,
        new SynthesizerSettings(sampleRate) { EnableReverbAndChorus = !DlsBanks.TryGetValue(font, out _) });
}
