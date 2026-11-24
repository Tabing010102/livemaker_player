namespace LiveMaker.Media.Audio;

/// <summary>Immutable, interleaved PCM. A silent clip stores only its timeline.</summary>
public sealed class AudioClip
{
    private readonly float[]? samples;
    internal ProgressiveAudio? Stream { get; private init; }
    public int SampleRate { get; }
    public int Channels { get; }
    public long FrameCount { get; }
    public long LoopStartFrame { get; }
    public long LoopEndFrame { get; }
    public bool IsSilent => samples is null && Stream is null;
    public bool IsProgressive => Stream is not null;
    public long PcmBytes => (long)(samples?.Length ?? 0) * sizeof(float) + (Stream?.ResidentBytes ?? 0);
    internal long BudgetBytes => PcmBytes + (Stream?.RetainedSourceBytes ?? 0);
    public TimeSpan Duration => TimeSpan.FromTicks((long)((Int128)FrameCount * TimeSpan.TicksPerSecond / SampleRate));

    public AudioClip(int sampleRate, int channels, ReadOnlySpan<float> samples, long loopStartFrame = 0, long? loopEndFrame = null)
        : this(sampleRate, channels, samples.Length / Math.Max(1, channels), loopStartFrame, loopEndFrame)
    {
        if (samples.Length % channels != 0) throw new ArgumentException("Incomplete PCM frame.", nameof(samples));
        foreach (float sample in samples)
            if (!float.IsFinite(sample)) throw new ArgumentException("PCM must be finite.", nameof(samples));
        this.samples = samples.ToArray();
    }

    // Decoder-only ownership transfer; callers of the public constructor still receive an immutable copy.
    internal static AudioClip TakeOwnership(int sampleRate, int channels, float[] samples, long loopStartFrame = 0, long? loopEndFrame = null)
        => new(sampleRate, channels, samples, loopStartFrame, loopEndFrame, owned: true);
    private AudioClip(int sampleRate, int channels, float[] samples, long loopStartFrame, long? loopEndFrame, bool owned)
        : this(sampleRate, channels, samples.Length / Math.Max(1, channels), loopStartFrame, loopEndFrame)
    {
        if (!owned || samples.Length % channels != 0) throw new ArgumentException("Incomplete PCM frame.", nameof(samples));
        foreach (float sample in samples) if (!float.IsFinite(sample)) throw new ArgumentException("PCM must be finite.", nameof(samples));
        this.samples = samples;
    }

    private AudioClip(int sampleRate, int channels, long frameCount, long loopStartFrame, long? loopEndFrame)
    {
        if (sampleRate is < 1 or > 384000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(channels));
        if (frameCount < 0 || frameCount > long.MaxValue / 384000) throw new ArgumentOutOfRangeException(nameof(frameCount));
        long end = loopEndFrame ?? frameCount;
        if (loopStartFrame < 0 || end > frameCount || (frameCount > 0 && loopStartFrame >= end))
            throw new ArgumentOutOfRangeException(nameof(loopStartFrame));
        SampleRate = sampleRate; Channels = channels; FrameCount = frameCount;
        LoopStartFrame = loopStartFrame; LoopEndFrame = end;
    }

    public static AudioClip Silence(int sampleRate, long frames, long loopStartFrame = 0) => new(sampleRate, 2, frames, loopStartFrame, null);
    internal static AudioClip Progressive(ProgressiveAudio source, long loopStart, long? loopEnd)
        => new(source.SampleRate, source.Channels, source.FrameCount, loopStart, loopEnd) { Stream = source };
    internal float Sample(long frame, int channel) => samples is null ? 0 : samples[checked((int)(frame * Channels + (Channels == 1 ? 0 : channel)))];
}
