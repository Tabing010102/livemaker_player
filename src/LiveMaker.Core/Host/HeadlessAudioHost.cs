using System.Buffers.Binary;

namespace LiveMaker.Core.Host;

/// <summary>Silent, virtual-clock audio. Header-derived lengths keep script waits finite without a device.</summary>
public sealed class HeadlessAudioHost : IAudioHost
{
    private sealed class Track(AudioDuration duration, long now, bool midi)
    {
        public bool Midi { get; } = midi;
        public AudioDuration Duration { get; set; } = duration;
        public double Position { get; set; }
        public long LastUpdate { get; set; } = now;
        public bool Playing { get; set; }
        public bool Paused { get; set; }
        public bool Repeat { get; set; }
        public double? FadeRemaining { get; set; }
    }
    private readonly Dictionary<string, Track> tracks = new(StringComparer.OrdinalIgnoreCase);
    public void Load(string name, string source, ReadOnlyMemory<byte> data, long now) => tracks[name] = new(AudioDuration.Read(data.Span), now, data.Span.StartsWith("MThd"u8));
    public void Play(string name, bool repeat, long now, double fadeInMs = 0)
    {
        if (!tracks.TryGetValue(name, out var track)) return;
        track.Repeat = repeat; track.Playing = track.Duration.Milliseconds > 0; track.Paused = false; track.LastUpdate = now;
        track.FadeRemaining = null;
    }
    public void Stop(string name) => tracks.Remove(name);
    public void SetPaused(string name, bool paused, long now)
    {
        if (tracks.TryGetValue(name, out var track)) { Advance(track, now); track.Paused = paused; }
    }
    public void Seek(string name, double positionMs, long now)
    {
        if (tracks.TryGetValue(name, out var track)) { track.Position = Math.Clamp(positionMs, 0, track.Duration.Milliseconds); track.LastUpdate = now; }
    }
    public void SetVolume(string name, double volume, double balance) { }
    public bool FadeOut(string name, double durationMs, string? retiringName = null)
    {
        if (tracks.TryGetValue(name, out var track))
        {
            if (retiringName is not null) { tracks.Remove(name); tracks[retiringName] = track; }
            track.FadeRemaining = Math.Max(0, durationMs);
            if (durationMs <= 0) track.Playing = false;
        }
        return true;
    }
    public void SetRepeat(string name, bool repeat, double? positionMs = null)
    {
        if (!tracks.TryGetValue(name, out var track)) return;
        track.Repeat = repeat;
        if (positionMs is not null && !track.Midi) track.Duration = track.Duration with { RepeatPositionMs = Math.Clamp(positionMs.Value, 0, Math.Max(0, track.Duration.Milliseconds - 1)) };
    }
    public AudioPlayback GetPlayback(string name) => tracks.TryGetValue(name, out var track)
        ? new(track.Duration.Milliseconds, track.Position, track.Playing, track.Paused, track.Duration.RepeatPositionMs) : default;
    public void Update(long now) { foreach (var track in tracks.Values) Advance(track, now); }
    private static void Advance(Track track, long now)
    {
        if (now < track.LastUpdate) throw new ArgumentOutOfRangeException(nameof(now), "Audio time must be monotonic.");
        if (track.Playing && !track.Paused)
        {
            double elapsed = now - track.LastUpdate;
            if (track.FadeRemaining is { } remaining)
            {
                elapsed = Math.Min(elapsed, remaining);
                track.FadeRemaining = remaining - elapsed;
                if (track.FadeRemaining <= 0) track.Playing = false;
            }
            track.Position += elapsed;
            if (track.Position >= track.Duration.Milliseconds)
            {
                if (track.Repeat && track.Duration.Milliseconds > track.Duration.RepeatPositionMs)
                    track.Position = track.Duration.RepeatPositionMs + (track.Position - track.Duration.Milliseconds) % (track.Duration.Milliseconds - track.Duration.RepeatPositionMs);
                else { track.Position = track.Duration.Milliseconds; track.Playing = false; }
            }
        }
        track.LastUpdate = now;
    }
}

public readonly record struct AudioDuration(double Milliseconds, double RepeatPositionMs = 0)
{
    public static AudioDuration Read(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith("OggS"u8)) return ReadOgg(data);
        if (data.StartsWith("MThd"u8)) return ReadMidi(data);
        if (data.StartsWith("RIFF"u8) && data.Length >= 12 && data.Slice(8, 4).SequenceEqual("WAVE"u8)) return ReadWave(data);
        return default;
    }
    private static AudioDuration ReadWave(ReadOnlySpan<byte> data)
    {
        uint rate = 0; uint length = 0;
        for (var p = 12; p + 8 <= data.Length;)
        {
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data[(p + 4)..]);
            if (size > data.Length - p - 8) throw new InvalidDataException("Truncated WAV chunk.");
            if (data.Slice(p, 4).SequenceEqual("fmt "u8) && size >= 16) rate = BinaryPrimitives.ReadUInt32LittleEndian(data[(p + 16)..]);
            if (data.Slice(p, 4).SequenceEqual("data"u8)) length = size;
            p += 8 + checked((int)size) + (int)(size & 1);
        }
        return new(rate > 0 ? length * 1000.0 / rate : 0);
    }
    private static AudioDuration ReadOgg(ReadOnlySpan<byte> data)
    {
        var id = data.IndexOf("\x01vorbis"u8);
        if (id < 0 || id + 16 > data.Length) return default;
        var rate = BinaryPrimitives.ReadUInt32LittleEndian(data[(id + 12)..]); long last = 0;
        for (var p = 0; p + 27 <= data.Length;)
        {
            if (!data.Slice(p, 4).SequenceEqual("OggS"u8)) throw new InvalidDataException("Invalid OGG page.");
            var segments = data[p + 26];
            if (p + 27 + segments > data.Length) throw new InvalidDataException("Truncated OGG lacing.");
            var granule = BinaryPrimitives.ReadInt64LittleEndian(data[(p + 6)..]); if (granule > last) last = granule;
            var size = 0; foreach (var count in data.Slice(p + 27, segments)) size += count;
            p += 27 + segments + size;
            if (p > data.Length) throw new InvalidDataException("Truncated OGG page payload.");
        }
        return new(rate > 0 ? last * 1000.0 / rate : 0);
    }
    private static AudioDuration ReadMidi(ReadOnlySpan<byte> data)
    {
        if (data.Length < 14) throw new InvalidDataException("Truncated MIDI header.");
        var division = BinaryPrimitives.ReadUInt16BigEndian(data[12..]);
        var p = 8 + checked((int)BinaryPrimitives.ReadUInt32BigEndian(data[4..]));
        var tempos = new List<(long Tick, int Tempo)> { (0, 500000) }; long endTick = 0, firstTick = long.MaxValue;
        int firstStatus = 0; bool hasVolumeControl = false;
        while (p + 8 <= data.Length)
        {
            var size = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data[(p + 4)..]));
            if (size < 0 || p + 8L + size > data.Length) throw new InvalidDataException("Truncated MIDI track.");
            var track = data.Slice(p + 8, size); p += 8 + size;
            var q = 0; long tick = 0; byte running = 0;
            while (q < track.Length)
            {
                tick += VariableLength(track, ref q);
                if (q >= track.Length) throw new InvalidDataException("Truncated MIDI event.");
                var status = track[q]; if (status >= 0x80) { q++; if (status < 0xf0) running = status; } else status = running;
                if (tick < firstTick) { firstTick = tick; firstStatus = status; }
                if (status == 0xff)
                {
                    if (q >= track.Length) throw new InvalidDataException("Truncated MIDI meta event.");
                    var type = track[q++]; var length = VariableLength(track, ref q);
                    if (length > track.Length - q) throw new InvalidDataException("Truncated MIDI meta payload.");
                    if (type == 0x51 && length == 3) tempos.Add((tick, track[q] << 16 | track[q + 1] << 8 | track[q + 2]));
                    q += length; if (type == 0x2f) break;
                }
                else if (status is 0xf0 or 0xf7)
                {
                    var length = VariableLength(track, ref q); q = checked(q + length);
                    if (q > track.Length) throw new InvalidDataException("Truncated MIDI SysEx.");
                }
                else
                {
                    if (status is < 0x80 or >= 0xf0) throw new InvalidDataException("Invalid MIDI running status.");
                    var length = (status & 0xf0) is 0xc0 or 0xd0 ? 1 : 2;
                    if (q + length > track.Length) throw new InvalidDataException("Truncated MIDI channel event.");
                    if ((status & 0xf0) == 0xb0 && track[q] == 7) hasVolumeControl = true;
                    q += length;
                }
            }
            endTick = Math.Max(endTick, tick);
        }
        double Milliseconds(long until)
        {
            if ((division & 0x8000) != 0)
            {
                var frames = -(sbyte)(division >> 8); return until * 1000.0 / ((frames == 29 ? 29.97 : frames) * (division & 255));
            }
            if (division == 0) throw new InvalidDataException("Invalid MIDI division.");
            long last = 0; var tempo = 500000; double micros = 0;
            foreach (var change in tempos.OrderBy(t => t.Tick))
            {
                if (change.Tick > until) break;
                micros += (change.Tick - last) * (double)tempo / division; last = change.Tick; tempo = change.Tempo;
            }
            return (micros + (until - last) * (double)tempo / division) / 1000;
        }
        // Match MidiDecoder's native first-event policy, including zero-time default CC7 insertion.
        long repeatTick = firstTick == long.MaxValue || !hasVolumeControl && firstStatus < 0xb0 ? 0 : firstTick;
        return new(Milliseconds(endTick), Milliseconds(repeatTick));
    }
    private static int VariableLength(ReadOnlySpan<byte> data, ref int p)
    {
        var result = 0;
        for (var i = 0; i < 4 && p < data.Length; i++)
        {
            var b = data[p++]; result = (result << 7) | (b & 127); if (b < 128) return result;
        }
        throw new InvalidDataException("Invalid MIDI variable length quantity.");
    }
}
