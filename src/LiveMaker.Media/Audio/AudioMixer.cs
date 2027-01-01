using System.Collections.Concurrent;

namespace LiveMaker.Media.Audio;

public sealed record PlaybackOptions(bool Loop = false, float Volume = 1, TimeSpan FadeIn = default, float Pan = 0);
public sealed record PlaybackState(TimeSpan Position, TimeSpan Duration, bool Playing, bool Paused, bool Looping, float Volume);

/// <summary>
/// Single output stream, float32 stereo. All control and render operations are serialized.
/// Decode outside this object; Render performs no I/O, decoding, allocation or user callbacks.
/// </summary>
public sealed partial class AudioMixer : IDisposable
{
    private readonly record struct VoiceState(long Phase, float Gain, bool Playing, bool Paused, bool Loop);

    private sealed class Voice(AudioClip clip, PlaybackOptions options)
    {
        public readonly AudioClip Clip = clip;
        public readonly ProgressiveAudio.Cursor? Cursor = clip.Stream?.CreateCursor();
        // Source frames with an exact OutputSampleRate denominator; no floating-point drift.
        public long Phase;
        public bool Playing = clip.FrameCount > 0, Paused, Loop = options.Loop, StopAfterFade;
        public long LoopStart = clip.LoopStartFrame, LoopEnd = clip.LoopEndFrame;
        public float Gain = options.Volume, FadeFrom, FadeTarget, Pan = options.Pan;
        public double Envelope, DecibelStep;
        public long FadeLength, FadeElapsed;

        // Writers already own gate. Keep the sequence odd only while copying the completed
        // state, so a reader never has to wait for the sample loop or a decoder request.
        private int sequence;
        private VoiceState published;
        public void Publish()
        {
            var next = new VoiceState(Phase, Gain, Playing && !Paused, Paused, Loop);
            int odd = Interlocked.Increment(ref sequence);
            published = next;
            Volatile.Write(ref sequence, unchecked(odd + 1));
        }

        public VoiceState Read()
        {
            var spin = new SpinWait();
            while (true)
            {
                int before = Volatile.Read(ref sequence);
                if ((before & 1) == 0)
                {
                    var result = published;
                    Thread.MemoryBarrier(); // Finish the entire copy before checking for an overlapping write.
                    if (before == Volatile.Read(ref sequence)) return result;
                }
                spin.SpinOnce();
            }
        }
    }

    private readonly object gate = new();
    private readonly ConcurrentDictionary<string, Voice> voices = new(StringComparer.Ordinal);
    // ConcurrentDictionary.Values allocates and has no stable order. Keep the original
    // dictionary for Render and session capture; modify both indexes only under gate.
    private readonly Dictionary<string, Voice> mixOrder = new(StringComparer.Ordinal);
    private readonly List<Task> retiring = [];
    public int OutputSampleRate { get; }
    private long underrunFrames;
    public long UnderrunFrames => Interlocked.Read(ref underrunFrames);
    private int masterVolume = 100;
    private int muted;
    private float targetGain = 1f;
    // Only Render advances the ramp. The device may split it over several callbacks.
    private readonly int rampFrames;
    private bool rendered;
    private float currentGain, rampTarget;
    private double gainStep;
    private int rampRemaining;

    /// <summary>Global output gain in percent. Voice gains remain unchanged.</summary>
    public int MasterVolume => Volatile.Read(ref masterVolume);

    /// <summary>Whether the final mixed output is muted.</summary>
    public bool Muted => Volatile.Read(ref muted) != 0;

    public AudioMixer(int outputSampleRate = 48000)
    {
        if (outputSampleRate is < 1 or > 384000) throw new ArgumentOutOfRangeException(nameof(outputSampleRate));
        OutputSampleRate = outputSampleRate;
        rampFrames = outputSampleRate * 8 / 1000;
    }

    /// <summary>Updates the global output gain without changing any individual voice.</summary>
    public void SetMasterAudio(int volume, bool muted)
    {
        volume = Math.Clamp(volume, 0, 100);
        Volatile.Write(ref masterVolume, volume);
        Volatile.Write(ref this.muted, muted ? 1 : 0);
        Volatile.Write(ref targetGain, muted ? 0f : volume / 100f);
    }

    public void Play(string name, AudioClip clip, PlaybackOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        options ??= new();
        ValidateVolume(options.Volume);
        if (!float.IsFinite(options.Pan) || Math.Abs(options.Pan) > 1) throw new ArgumentOutOfRangeException(nameof(options));
        long fade = FadeFrames(options.FadeIn);
        var voice = new Voice(clip, options);
        if (fade > 0) { voice.Gain = 0; StartFade(voice, options.Volume, fade, false); }
        lock (gate)
        {
            mixOrder.TryGetValue(name, out var previous);
            Install(name, voice);
            Retire(previous);
        }
    }

    private void Install(string name, Voice voice)
    {
        voice.Publish();
        mixOrder[name] = voice;
        voices[name] = voice;
    }

    // The VM consumes the value directly. Keep the existing public reference type for callers.
    internal (TimeSpan Position, TimeSpan Duration, bool Playing, bool Paused, bool Looping, float Volume)? ReadState(string name)
    {
        if (!voices.TryGetValue(name, out var voice)) return null;
        var state = voice.Read();
        long ticks = (long)((Int128)state.Phase * TimeSpan.TicksPerSecond / ((long)OutputSampleRate * voice.Clip.SampleRate));
        return (TimeSpan.FromTicks(ticks), voice.Clip.Duration, state.Playing, state.Paused, state.Loop, state.Gain);
    }

    public PlaybackState? GetState(string name) => ReadState(name) is { } s
        ? new(s.Position, s.Duration, s.Playing, s.Paused, s.Looping, s.Volume) : null;

    public void Pause(string name, bool paused = true)
    {
        lock (gate) if (voices.TryGetValue(name, out var v)) { v.Paused = paused; v.Publish(); }
    }
    public void SetPan(string name, float pan)
    {
        if (!float.IsFinite(pan) || Math.Abs(pan) > 1) throw new ArgumentOutOfRangeException(nameof(pan));
        lock (gate) if (voices.TryGetValue(name, out var v)) v.Pan = pan;
    }
    public void Remove(string name)
    {
        lock (gate)
        {
            mixOrder.Remove(name);
            if (voices.TryRemove(name, out var previous)) Retire(previous);
        }
    }
    private void Retire(Voice? voice)
    {
        if (voice?.Cursor is not { } cursor) return;
        cursor.Dispose(); retiring.RemoveAll(t => t.IsCompleted); retiring.Add(cursor.Completion);
    }
    public void Dispose()
    {
        Task[] pending;
        lock (gate)
        {
            ClearVoices();
            pending = retiring.ToArray(); retiring.Clear();
        }
        Task.WaitAll(pending, TimeSpan.FromSeconds(7));
    }
    private void ClearVoices()
    {
        voices.Clear();
        foreach (var voice in mixOrder.Values) Retire(voice);
        mixOrder.Clear();
    }
    /// <summary>Offline/test pre-roll only. Never called from Render or the real-time Player loop.</summary>
    public async Task<bool> WaitForBufferAsync(string name, TimeSpan position, TimeSpan timeout)
    {
        ProgressiveAudio.Cursor? cursor; long frame;
        lock (gate)
        {
            if (!voices.TryGetValue(name, out var v)) return false;
            // GetState truncates to 100 ns. Rounding that public time down again can select the
            // already-evicted preceding page (e.g. frame 16384 -> 341.3333 ms -> frame 16383).
            cursor = v.Cursor;
            frame = (long)(((Int128)Math.Max(0, position.Ticks) * v.Clip.SampleRate + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond);
        }
        return await WaitForCursor(cursor, frame, timeout).ConfigureAwait(false);
    }
    private static async Task<bool> WaitForCursor(ProgressiveAudio.Cursor? cursor, long frame, TimeSpan timeout)
    {
        if (cursor is null) return true;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!cursor.IsReady(frame))
        {
            if (cursor.Failure is { } error) throw new InvalidDataException("Background audio decoding failed.", error);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started) >= timeout) return false;
            await Task.Delay(2).ConfigureAwait(false);
        }
        return true;
    }
    public void Stop(string name, TimeSpan fadeOut = default, bool decibelFade = false, string? retiringName = null)
    {
        long frames = FadeFrames(fadeOut);
        lock (gate)
            if (voices.TryGetValue(name, out var v))
            {
                if (frames == 0) v.Playing = false;
                else
                {
                    StartFade(v, 0, frames, true);
                    // Native PCM interpolates half the distance in hundredths of a dB towards -10000,
                    // then stops. Compute the ratio once, outside Render's per-sample hot path.
                    if (decibelFade && v.Gain > 0)
                    {
                        v.Envelope = v.Gain;
                        v.DecibelStep = Math.Pow(Math.Min(1, 1e-5 / v.Gain), 0.5 / frames);
                    }
                }
                if (retiringName is not null && name != retiringName)
                {
                    mixOrder.Remove(retiringName, out var previous);
                    mixOrder.Remove(name); voices.TryRemove(name, out _);
                    Install(retiringName, v);
                    Retire(previous);
                }
                else v.Publish();
            }
    }

    public void SetVolume(string name, float volume, TimeSpan fade = default)
    {
        ValidateVolume(volume);
        long frames = FadeFrames(fade);
        lock (gate) if (voices.TryGetValue(name, out var v)) { StartFade(v, volume, frames, false); v.Publish(); }
    }

    public void Seek(string name, TimeSpan position)
    {
        lock (gate)
            if (voices.TryGetValue(name, out var v))
            {
                var phase = (Int128)Math.Max(0, position.Ticks) * v.Clip.SampleRate * OutputSampleRate / TimeSpan.TicksPerSecond;
                v.Phase = (long)Int128.Min(phase, (Int128)v.Clip.FrameCount * OutputSampleRate);
                v.Playing = v.Phase < v.Clip.FrameCount * OutputSampleRate;
                v.Cursor?.Request(v.Phase / OutputSampleRate, v.Loop, v.LoopStart, v.LoopEnd);
                v.Cursor?.Seek(v.Phase / OutputSampleRate);
                v.Publish();
            }
    }

    public void SetLoop(string name, bool loop, TimeSpan? repeatPosition = null)
    {
        lock (gate)
            if (voices.TryGetValue(name, out var v))
            {
                if (repeatPosition is { } p)
                {
                    long frame = (long)((Int128)p.Ticks * v.Clip.SampleRate / TimeSpan.TicksPerSecond);
                    if (frame < 0 || frame >= v.LoopEnd) throw new ArgumentOutOfRangeException(nameof(repeatPosition));
                    v.LoopStart = frame;
                }
                v.Loop = loop;
                v.Cursor?.Request(v.Phase / OutputSampleRate, v.Loop, v.LoopStart, v.LoopEnd);
                v.Publish();
            }
    }

    public void Render(Span<float> interleavedStereo)
    {
        if (interleavedStereo.Length % 2 != 0) throw new ArgumentException("Expected stereo frames.", nameof(interleavedStereo));
        if (interleavedStereo.IsEmpty) return;
        interleavedStereo.Clear();
        lock (gate)
        {
            float target = Volatile.Read(ref targetGain);
            if (!rendered || rampFrames == 0)
            {
                // Startup and restored sessions must use the latest preference from sample one.
                currentGain = rampTarget = target;
                rendered = true;
            }
            else if (target != rampTarget)
            {
                rampTarget = target;
                gainStep = ((double)target - currentGain) / rampFrames;
                rampRemaining = rampFrames;
            }
            bool silent = currentGain == 0f && target == 0f;
            foreach (var pair in mixOrder)
            {
                var v = pair.Value;
                if (!v.Playing || v.Paused) continue;
                long end = (v.Loop ? v.LoopEnd : v.Clip.FrameCount) * OutputSampleRate;
                long start = v.LoopStart * OutputSampleRate;
                for (int i = 0; i < interleavedStereo.Length && v.Playing; i += 2)
                {
                    if (v.Phase >= end)
                    {
                        if (v.Loop) v.Phase = start + (v.Phase - end) % (end - start);
                        else { v.Phase = end; v.Playing = false; break; }
                    }
                    long frame = v.Phase / OutputSampleRate;
                    float fraction = (float)(v.Phase % OutputSampleRate) / OutputSampleRate;
                    long next = frame + 1;
                    if (next >= (v.Loop ? v.LoopEnd : v.Clip.FrameCount)) next = v.Loop ? v.LoopStart : frame;
                    bool ready = true;
                    for (int channel = 0; channel < 2; channel++)
                    {
                        float a, b;
                        if (v.Cursor is { } cursor)
                        {
                            bool firstReady = cursor.TrySample(frame, channel, out a);
                            bool nextReady = cursor.TrySample(next, channel, out b);
                            if (!firstReady || fraction != 0 && !nextReady) { a = b = 0; ready = false; }
                        }
                        else { a = v.Clip.Sample(frame, channel); b = v.Clip.Sample(next, channel); }
                        float pan = channel == 0 ? 1 - Math.Max(0, v.Pan) : 1 + Math.Min(0, v.Pan);
                        if (!silent) interleavedStereo[i + channel] += (a + (b - a) * fraction) * v.Gain * pan;
                    }
                    if (!ready) Interlocked.Increment(ref underrunFrames);
                    v.Phase += v.Clip.SampleRate;
                    if (v.FadeElapsed < v.FadeLength)
                    {
                        v.FadeElapsed++;
                        v.Gain = v.DecibelStep > 0 ? (float)(v.Envelope *= v.DecibelStep)
                            : v.FadeFrom + (v.FadeTarget - v.FadeFrom) * (float)((double)v.FadeElapsed / v.FadeLength);
                        if (v.FadeElapsed == v.FadeLength && v.StopAfterFade) { v.Gain = 0; v.Playing = false; }
                    }
                }
                if (v.Phase >= end)
                {
                    if (v.Loop) v.Phase = start + (v.Phase - end) % (end - start);
                    else { v.Phase = end; v.Playing = false; }
                }
                v.Cursor?.Request(v.Phase / OutputSampleRate, v.Loop, v.LoopStart, v.LoopEnd);
                v.Publish();
            }
            if (silent) return;
            int sample = 0;
            while (rampRemaining > 0 && sample < interleavedStereo.Length)
            {
                // Count back from the exact endpoint to avoid accumulating float rounding error.
                currentGain = (float)(target - gainStep * --rampRemaining);
                interleavedStereo[sample] = Math.Clamp(interleavedStereo[sample], -1, 1) * currentGain;
                interleavedStereo[sample + 1] = Math.Clamp(interleavedStereo[sample + 1], -1, 1) * currentGain;
                sample += 2;
            }
            for (; sample < interleavedStereo.Length; sample++)
                interleavedStereo[sample] = Math.Clamp(interleavedStereo[sample], -1, 1) * target;
        }
    }

    private long FadeFrames(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        return (long)(((Int128)duration.Ticks * OutputSampleRate + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond);
    }

    private static void StartFade(Voice v, float target, long frames, bool stop)
    {
        v.FadeFrom = v.Gain; v.FadeTarget = target; v.FadeLength = frames; v.FadeElapsed = 0; v.StopAfterFade = stop;
        v.DecibelStep = 0;
        if (frames == 0) v.Gain = target;
    }

    private static void ValidateVolume(float volume)
    {
        if (!float.IsFinite(volume) || volume is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(volume));
    }
}
