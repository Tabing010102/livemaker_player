using LiveMaker.Core.Host;

namespace LiveMaker.Media.Audio;

internal sealed record SessionVoice(string Name, long Phase, bool Playing, bool Paused, bool Loop, long Start, long End,
    float Gain, float Pan, float FadeFrom, float FadeTarget, long FadeLength, long FadeElapsed, bool StopAfterFade,
    double Envelope, double DecibelStep);
internal sealed record SessionTrack(string Name, string Source, string Key, float Volume, float Pan, double Start, double? RepeatPosition, bool Repeat);
internal sealed record MixerSession(int Rate, long LastTime, long Remainder, SessionTrack[] Tracks, SessionVoice[] Voices);

public sealed partial class MixerAudioHost
{
    private Dictionary<string, AudioPlayback>? frozenPlayback;
    // The device continues rendering. Native slot fields and the high-precision voice block
    // must describe the same callback boundary even if freezing the scene takes several frames.
    internal T WithFrozenPlayback<T>(Func<MixerSession, T> capture)
    {
        var state = CaptureSession(); var voices = state.Voices.ToDictionary(v => v.Name, StringComparer.OrdinalIgnoreCase);
        var view = new Dictionary<string, AudioPlayback>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, t) in tracks)
        {
            voices.TryGetValue(name, out var v);
            double position = v is null ? t.StartPosition : TimeSpan.FromTicks((long)((Int128)v.Phase * TimeSpan.TicksPerSecond / ((long)state.Rate * t.Clip.SampleRate))).TotalMilliseconds;
            view.Add(name, new(t.Clip.Duration.TotalMilliseconds, position, v is { Playing: true, Paused: false }, v?.Paused == true,
                t.RepeatPosition ?? t.Clip.LoopStartFrame * 1000.0 / t.Clip.SampleRate));
        }
        frozenPlayback = view;
        try { return capture(state); } finally { frozenPlayback = null; }
    }
    internal MixerSession CaptureSession() => new(Mixer.OutputSampleRate, lastTime, remainder,
        tracks.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => new SessionTrack(t.Key, t.Value.Source, t.Value.Key,
            t.Value.Volume, t.Value.Pan, t.Value.StartPosition, t.Value.RepeatPosition, t.Value.Repeat)).ToArray(), Mixer.CaptureVoices());

    // This host has no device callback until its VM and first picture are ready. A retiring
    // fade may own a clip that is no longer attached to a public scene object.
    internal void RestoreSession(MixerSession state, Func<string, byte[]> read)
    {
        if (Mixer.OutputSampleRate != state.Rate || state.LastTime < 0 || state.Remainder is < 0 or >= 1000) throw new InvalidDataException("Invalid mixer clock.");
        if (state.Tracks.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != state.Tracks.Length) throw new InvalidDataException("Duplicate saved track.");
        foreach (var name in tracks.Keys.Except(state.Tracks.Select(t => t.Name), StringComparer.OrdinalIgnoreCase).ToArray()) Stop(name);
        foreach (var saved in state.Tracks)
        {
            if (!tracks.TryGetValue(saved.Name, out var track) || saved.Source.Length > 0 && track.Key != saved.Key)
            {
                Load(saved.Name, saved.Source, read(saved.Source), state.LastTime); track = tracks[saved.Name];
            }
            if (saved.Source.Length > 0 && track.Key != saved.Key || !float.IsFinite(saved.Volume) || !float.IsFinite(saved.Pan)) throw new InvalidDataException("Invalid audio track.");
            track.Volume = saved.Volume; track.Pan = saved.Pan; track.StartPosition = saved.Start;
            track.RepeatPosition = saved.RepeatPosition; track.Repeat = saved.Repeat;
        }
        Mixer.RestoreVoices(state.Voices, name => tracks[name].Clip);
        if (!VirtualClock) Mixer.PrimeVoices();
        lastTime = state.LastTime; remainder = state.Remainder;
    }
}

public sealed partial class AudioMixer
{
    internal SessionVoice[] CaptureVoices()
    {
        lock (gate) return mixOrder.Select(p =>
        {
            var v = p.Value;
            return new SessionVoice(p.Key, v.Phase, v.Playing, v.Paused, v.Loop, v.LoopStart, v.LoopEnd, v.Gain, v.Pan,
                v.FadeFrom, v.FadeTarget, v.FadeLength, v.FadeElapsed, v.StopAfterFade, v.Envelope, v.DecibelStep);
        }).ToArray(); // Keep floating-point accumulation order.
    }

    internal void RestoreVoices(SessionVoice[] saved, Func<string, AudioClip> source)
    {
        lock (gate) RestoreOrdered(saved, source);
    }

    private void RestoreOrdered(SessionVoice[] saved, Func<string, AudioClip> source)
    {
        ClearVoices(); // Remove leaves holes which Dictionary would refill in reverse order.
        foreach (var v in saved)
        {
            var clip = source(v.Name);
            if (v.Phase < 0 || v.Phase > checked(clip.FrameCount * OutputSampleRate) || v.Start < 0 || v.End < v.Start || v.End > clip.FrameCount ||
                v.Loop && v.Playing && v.End <= v.Start || v.FadeElapsed < 0 || v.FadeLength < v.FadeElapsed || !float.IsFinite(v.Gain) || !float.IsFinite(v.Pan) ||
                !float.IsFinite(v.FadeTarget) || !float.IsFinite(v.FadeFrom) || !double.IsFinite(v.Envelope) || !double.IsFinite(v.DecibelStep))
                throw new InvalidDataException("Invalid saved voice.");
            if (voices.ContainsKey(v.Name)) throw new InvalidDataException("Duplicate saved voice.");
            var live = new Voice(clip, new())
            {
                Phase = v.Phase, Playing = v.Playing, Paused = v.Paused, Loop = v.Loop, LoopStart = v.Start, LoopEnd = v.End,
                Gain = v.Gain, Pan = v.Pan, FadeFrom = v.FadeFrom, FadeTarget = v.FadeTarget, FadeLength = v.FadeLength,
                FadeElapsed = v.FadeElapsed, StopAfterFade = v.StopAfterFade, Envelope = v.Envelope, DecibelStep = v.DecibelStep
            };
            Install(v.Name, live);
            live.Cursor?.Request(v.Phase / OutputSampleRate, v.Loop, v.Start, v.End);
            live.Cursor?.Seek(v.Phase / OutputSampleRate);
        }
    }

    // Only the staging mixer is primed; there is no device callback and no device lock here.
    internal void PrimeVoices()
    {
        var ready = mixOrder.Values.Where(v => v.Playing && v.Cursor is not null && v.Phase / OutputSampleRate < v.Clip.FrameCount)
            .Select(v => WaitForCursor(v.Cursor, v.Phase / OutputSampleRate, TimeSpan.FromSeconds(5)));
        try
        {
            if (Task.WhenAll(ready).GetAwaiter().GetResult().Contains(false)) throw new TimeoutException("Audio pre-roll timed out.");
        }
        // The snapshot voice data has already been validated; a decoder failure is a playback error.
        catch (InvalidDataException e) { throw new InvalidOperationException(e.InnerException?.Message ?? e.Message, e); }
    }
}
