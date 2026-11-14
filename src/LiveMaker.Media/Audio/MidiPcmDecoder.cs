using MeltySynth;

namespace LiveMaker.Media.Audio;

/// <summary>Normal playback uses the unmodified sequencer. Discontinuous seeks chase state, never notes or PCM.</summary>
internal sealed class MidiPcmDecoder : ISeekablePcmDecoder
{
    private readonly Synthesizer? synth;
    private readonly MidiFile? midi;
    private readonly MidiDecoder.StateEvent[] events;
    private MidiFileSequencer? sequencer;
    private long currentTicks;
    private int index, blockRemaining;
    public MidiPcmDecoder(byte[] bytes, MidiDecoder.StateEvent[] events, SoundFont? font)
    {
        this.events = events;
        if (font is null) return;
        synth = MidiSynthesis.Create(font);
        using var input = new MemoryStream(bytes, false);
        midi = new(input);
        Start();
    }
    private void Start()
    {
        sequencer = new(synth!); sequencer.Play(midi!, false);
        currentTicks = 0; index = 0; blockRemaining = 0;
    }
    public void Seek(long targetFrame)
    {
        if (targetFrame < 0) throw new ArgumentOutOfRangeException(nameof(targetFrame));
        if (synth is null) return;
        if (targetFrame == 0) { Start(); return; }
        sequencer = null; synth.Reset(); index = 0; blockRemaining = 0;
        long ticks = (long)((Int128)targetFrame * TimeSpan.TicksPerSecond / synth.SampleRate);
        currentTicks = ticks;
        // Native D8290 skips both note classes, while preserving ordered CC/RPN/program/pitch events.
        // A fresh synth has no live voices; reset also makes backward and repeated seeks deterministic.
        while (index < events.Length && events[index].TimeTicks < ticks)
        {
            var e = events[index++];
            if ((e.Status & 0xf0) is not (0x80 or 0x90)) Send(e);
        }
    }
    private void Send(MidiDecoder.StateEvent e) => synth!.ProcessMidiMessage(e.Status & 15, e.Status & 0xf0, e.Data1, e.Data2);
    public int Read(float[] samples, int offset, int count)
    {
        if ((count & 1) != 0) throw new ArgumentException("Expected stereo PCM.", nameof(count));
        if (synth is null) samples.AsSpan(offset, count).Clear();
        else if (sequencer is not null) sequencer.RenderInterleaved(samples.AsSpan(offset, count));
        else
        {
            int written = 0;
            while (written < count)
            {
                if (blockRemaining == 0)
                {
                    while (index < events.Length && events[index].TimeTicks <= currentTicks) Send(events[index++]);
                    currentTicks += (long)((double)synth.BlockSize / synth.SampleRate * TimeSpan.TicksPerSecond);
                    blockRemaining = synth.BlockSize;
                }
                int frames = Math.Min(blockRemaining, (count - written) / 2);
                synth.RenderInterleaved(samples.AsSpan(offset + written, frames * 2));
                written += frames * 2; blockRemaining -= frames;
            }
        }
        return count;
    }
    public void Dispose() { }
}
