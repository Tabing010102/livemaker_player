using System.Security.Cryptography;
using System.Diagnostics;
using LiveMaker.Media.Diagnostics;
using MeltySynth;
using LiveMaker.Core.Host;

namespace LiveMaker.Media.Audio;

/// <summary>Millisecond VM properties over a PCM mixer; virtual runs consume PCM without opening a device.</summary>
public sealed partial class MixerAudioHost(AudioMixer mixer, bool virtualClock, Lazy<SoundFont?> midiBank, long budgetBytes = MixerAudioHost.DefaultBudgetBytes, Video.FfmpegBackend? external = null, CacheLifetime? lifetime = null) : IAudioHost, IDisposable
{
    public const long DefaultBudgetBytes = 64L * 1024 * 1024;
    public MixerAudioHost(AudioMixer mixer, string? soundFont = null, bool virtualClock = false, long budgetBytes = DefaultBudgetBytes,
        Video.FfmpegBackend? external = null, Task<SoundFont?>? bank = null, CacheLifetime? lifetime = null)
        : this(mixer, virtualClock, bank is not null ? new(bank.GetAwaiter().GetResult) :
            MidiBank.Prepare(() => !string.IsNullOrEmpty(soundFont) && File.Exists(soundFont) ? new SoundFont(soundFont) : null, !string.IsNullOrEmpty(soundFont)), budgetBytes, external, lifetime) { }
    private sealed class Track(AudioClip clip, bool midi, string key)
    {
        public string Key { get; } = key;
        public string Source { get; init; } = "";
        public AudioClip Clip { get; } = clip;
        public bool Midi { get; } = midi;
        public float Volume = 1, Pan;
        public double? RepeatPosition;
        public double StartPosition;
        public bool Repeat;
    }
    private readonly Dictionary<string, Track> tracks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> pinned = new(StringComparer.Ordinal);
    private readonly BudgetCache<string, AudioClip> cache = new(budgetBytes, StringComparer.Ordinal, lifetime);
    private readonly float[] scratch = new float[4096];
    private long lastTime, remainder, nextExternalClip;
    public AudioMixer Mixer { get; } = mixer;
    public bool VirtualClock { get; } = virtualClock;
    public long BudgetBytes
    {
        get => cache.BudgetBytes;
        set { long previous = cache.BudgetBytes; cache.BudgetBytes = value; if (value < previous) Trim(); }
    }
    public Action<MediaOperation>? Operation { get; set; }
    public CacheStatistics Statistics
    {
        get
        {
            // Worker PCM windows can grow or shrink since the last track change. Read each clip's
            // current charge once so a shared/paused track contributes the same bytes to both totals.
            long bytes = 0, pinnedBytes = 0;
            foreach (var (key, clip) in cache.Entries)
            {
                long size = clip.BudgetBytes;
                bytes += size;
                if (pinned.Contains(key)) pinnedBytes += size;
            }
            return cache.Statistics with { Bytes = bytes, PinnedBytes = pinnedBytes, UnderrunFrames = Mixer.UnderrunFrames };
        }
    }
    public void Trim()
    {
        foreach (var entry in cache.Entries) cache.UpdateSize(entry.Key, entry.Value.BudgetBytes);
        pinned.Clear();
        foreach (var track in tracks.Values) pinned.Add(track.Key);
        cache.Trim((key, _) => pinned.Contains(key));
    }
    // Track mutations already census every loaded (including paused) clip. A periodic idle
    // check can do nothing until a content-keyed clip has lost its last track.
    public void TrimIdle() { if (lifetime?.IdleSeconds != 0 && cache.Count > pinned.Count) Trim(); }
    public void Load(string name, string source, ReadOnlyMemory<byte> data, long now)
    {
        var key = Convert.ToHexString(SHA256.HashData(data.Span));
        if (!cache.TryGet(key, out var clip))
        {
            long started = Stopwatch.GetTimestamp();
            bool midi = data.Span.StartsWith("MThd"u8);
            clip = midi ? OpenMidi(data.ToArray())
                : data.Span.StartsWith("OggS"u8) ? ProgressiveDecoders.Ogg(data.ToArray())
                : data.Span.StartsWith("RIFF"u8) && data.Length >= 12 && data.Span.Slice(8, 4).SequenceEqual("WAVE"u8) ? WaveDecoder.Open(data.ToArray())
                : external?.Prepare(data) is { } asset ? external.Audio(asset) : AudioClip.Silence(48000, 0);
            cache.Set(key, clip, clip.BudgetBytes);
            Operation?.Invoke(new(midi ? "midi-open-prefix" : "audio-open-prefix", source, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        }
        Mixer.Remove(Key(name)); tracks[name] = new(clip, data.Span.StartsWith("MThd"u8), key) { Source = source }; Trim();
    }
    // Load runs before the voice is published, outside the mixer lock. Even an unpredicted
    // MIDI has its bank and first PCM block before the device can advance its clock.
    private AudioClip OpenMidi(byte[] data) => midiBank.Value is { } font ? ProgressiveDecoders.Midi(data, () => font)
        : MidiDecoder.DecodeWithSoundFont(data, null, out _);
    public void LoadClip(string name, AudioClip clip)
    {
        string key = FormattableString.Invariant($"external:{++nextExternalClip}");
        Mixer.Remove(Key(name)); tracks[name] = new(clip, false, key); cache.Set(key, clip, clip.BudgetBytes); Trim();
    }
    private static string Key(string name) => name.ToUpperInvariant();
    public void Play(string name, bool repeat, long now, double fadeInMs = 0)
    {
        if (!tracks.TryGetValue(name, out var track)) return;
        Mixer.Play(Key(name), track.Clip, new(repeat, track.Volume, TimeSpan.FromMilliseconds(fadeInMs), track.Pan));
        if (track.StartPosition > 0) Mixer.Seek(Key(name), TimeSpan.FromMilliseconds(track.StartPosition));
        SetRepeat(name, repeat, track.RepeatPosition);
    }
    public void Stop(string name)
    {
        Mixer.Remove(Key(name));
        // Movie clips are per-track entries; unlike content-keyed audio, they can never yield a cache hit.
        if (tracks.Remove(name, out var track) && track.Key.StartsWith("external:", StringComparison.Ordinal)) cache.Remove(track.Key);
        Trim();
    }
    public bool FadeOut(string name, double durationMs, string? retiringName = null)
    {
        if (!tracks.TryGetValue(name, out var track)) return true;
        if (retiringName is not null) { tracks.Remove(name); tracks[retiringName] = track; }
        Mixer.Stop(Key(name), TimeSpan.FromMilliseconds(durationMs), !track.Midi, retiringName is null ? null : Key(retiringName));
        return true;
    }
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
        if (frozenPlayback is not null) return frozenPlayback.GetValueOrDefault(name);
        if (!tracks.TryGetValue(name, out var track)) return default;
        var state = Mixer.ReadState(Key(name));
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
    public void Dispose() { Mixer.Dispose(); tracks.Clear(); pinned.Clear(); cache.Clear(); }
}
