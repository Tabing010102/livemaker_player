using System.Security.Cryptography;
using System.Diagnostics;
using LiveMaker.Media.Diagnostics;
using MeltySynth;
using LiveMaker.Core.Host;

namespace LiveMaker.Media.Audio;

/// <summary>Millisecond VM properties over a PCM mixer; virtual runs consume PCM without opening a device.</summary>
public sealed class MixerAudioHost(AudioMixer mixer, string? soundFont = null, bool virtualClock = false, long budgetBytes = MixerAudioHost.DefaultBudgetBytes) : IAudioHost
{
    public const long DefaultBudgetBytes = 128L * 1024 * 1024;
    private sealed class Track(AudioClip clip, bool midi, string key)
    {
        public string Key { get; } = key;
        public AudioClip Clip { get; } = clip;
        public bool Midi { get; } = midi;
        public float Volume = 1, Pan;
        public double? RepeatPosition;
        public double StartPosition;
        public bool Repeat;
    }
    private readonly Dictionary<string, Track> tracks = new(StringComparer.OrdinalIgnoreCase);
    private readonly BudgetCache<string, AudioClip> cache = new(budgetBytes, StringComparer.Ordinal);
    private SoundFont? loadedSoundFont;
    private readonly float[] scratch = new float[4096];
    private long lastTime, remainder;
    public AudioMixer Mixer { get; } = mixer;
    public bool VirtualClock { get; } = virtualClock;
    public Action<MediaOperation>? Operation { get; set; }
    public CacheStatistics Statistics => cache.Statistics;
    public void Trim()
    {
        var pinned = tracks.Values.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        cache.Trim((key, _) => pinned.Contains(key));
    }
    public void Load(string name, string source, ReadOnlyMemory<byte> data, long now)
    {
        var key = Convert.ToHexString(SHA256.HashData(data.Span));
        if (!cache.TryGet(key, out var clip))
        {
            long started = Stopwatch.GetTimestamp();
            bool midi = data.Span.StartsWith("MThd"u8);
            if (midi && loadedSoundFont is null && !string.IsNullOrEmpty(soundFont) && File.Exists(soundFont)) loadedSoundFont = new SoundFont(soundFont);
            clip = midi ? MidiDecoder.DecodeWithSoundFont(data.ToArray(), loadedSoundFont, out _) : AudioDecoder.Decode(data.ToArray());
            cache.Set(key, clip, clip.PcmBytes);
            Operation?.Invoke(new(data.Span.StartsWith("MThd"u8) ? "midi-synthesis" : "audio-decode", source, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        }
        Mixer.Remove(Key(name)); tracks[name] = new(clip, data.Span.StartsWith("MThd"u8), key); Trim();
    }
    private static string Key(string name) => name.ToUpperInvariant();
    public void Play(string name, bool repeat, long now, double fadeInMs = 0)
    {
        if (!tracks.TryGetValue(name, out var track)) return;
        Mixer.Play(Key(name), track.Clip, new(repeat, track.Volume, TimeSpan.FromMilliseconds(fadeInMs), track.Pan));
        if (track.StartPosition > 0) Mixer.Seek(Key(name), TimeSpan.FromMilliseconds(track.StartPosition));
        SetRepeat(name, repeat, track.RepeatPosition);
    }
    public void Stop(string name) { Mixer.Remove(Key(name)); tracks.Remove(name); Trim(); }
    public bool FadeOut(string name, double durationMs) { Mixer.Stop(Key(name), TimeSpan.FromMilliseconds(durationMs)); return true; }
    public void SetPaused(string name, bool paused, long now) => Mixer.Pause(Key(name), paused);
    public void Seek(string name, double positionMs, long now)
    {
        if (!tracks.TryGetValue(name, out var track)) return;
        track.StartPosition = Math.Clamp(positionMs, 0, track.Clip.Duration.TotalMilliseconds);
        Mixer.Seek(Key(name), TimeSpan.FromMilliseconds(track.StartPosition));
    }
    public void SetVolume(string name, double volume, double balance)
    {
        if (!tracks.TryGetValue(name, out var track)) return;
        track.Volume = (float)Math.Clamp(volume, 0, 1); track.Pan = (float)Math.Clamp(balance, -1, 1);
        Mixer.SetVolume(Key(name), track.Volume); Mixer.SetPan(Key(name), track.Pan);
    }
    public void SetRepeat(string name, bool repeat, double? positionMs = null)
    {
        if (!tracks.TryGetValue(name, out var track)) return;
        track.Repeat = repeat;
        // MIDI loop points come from the MIDI timeline, not PR_REPEATPOS.
        if (positionMs is not null && !track.Midi)
            track.RepeatPosition = Math.Clamp(positionMs.Value, 0, Math.Max(0, track.Clip.Duration.TotalMilliseconds - 1000.0 / track.Clip.SampleRate));
        Mixer.SetLoop(Key(name), repeat, track.RepeatPosition is { } ms ? TimeSpan.FromMilliseconds(ms) : null);
    }
    public AudioPlayback GetPlayback(string name)
    {
        if (!tracks.TryGetValue(name, out var track)) return default;
        var state = Mixer.GetState(Key(name));
        return new(track.Clip.Duration.TotalMilliseconds, state?.Position.TotalMilliseconds ?? track.StartPosition,
            state?.Playing ?? false, state?.Paused ?? false,
            track.RepeatPosition ?? track.Clip.LoopStartFrame * 1000.0 / track.Clip.SampleRate);
    }
    public void Update(long now)
    {
        if (now < lastTime) throw new ArgumentOutOfRangeException(nameof(now));
        if (VirtualClock)
        {
            var numerator = checked((now - lastTime) * Mixer.OutputSampleRate + remainder);
            var frames = numerator / 1000; remainder = numerator % 1000;
            while (frames > 0)
            {
                int count = (int)Math.Min(frames, scratch.Length / 2);
                Mixer.Render(scratch.AsSpan(0, count * 2)); frames -= count;
            }
        }
        lastTime = now;
    }
}
