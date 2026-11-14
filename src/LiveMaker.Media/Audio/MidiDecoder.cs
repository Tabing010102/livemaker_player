using System.Buffers.Binary;
using MeltySynth;

namespace LiveMaker.Media.Audio;

public enum MidiLoopPolicy { FirstCc111, LastCc111, WholeFile, FirstEvent }
public sealed record MidiLoopMarker(int Track, long Tick, int Channel, int Value, double Seconds);
public sealed record MidiMetadata(int Format, int Tracks, int PulsesPerQuarter, double Seconds, IReadOnlyList<MidiLoopMarker> LoopMarkers)
{
    public double FirstEventSeconds { get; init; }
}

public static class MidiDecoder
{
    internal readonly record struct StateEvent(long TimeTicks, int Status, int Data1, int Data2);
    internal static StateEvent[] StateEvents(byte[] bytes)
    {
        var events = new List<StateEvent>();
        Inspect(bytes, events);
        return events.ToArray();
    }
    /// <summary>Offline synthesis keeps file I/O and SoundFont loading off the audio thread.</summary>
    public static AudioClip Decode(byte[] bytes, string? soundFontPath, out MidiMetadata metadata,
        int sampleRate = 48000, MidiLoopPolicy loopPolicy = MidiLoopPolicy.FirstEvent)
        => DecodeWithSoundFont(bytes, !string.IsNullOrEmpty(soundFontPath) && File.Exists(soundFontPath) ? new SoundFont(soundFontPath) : null, out metadata, sampleRate, loopPolicy);

    public static AudioClip DecodeWithSoundFont(byte[] bytes, SoundFont? soundFont, out MidiMetadata metadata,
        int sampleRate = 48000, MidiLoopPolicy loopPolicy = MidiLoopPolicy.FirstEvent)
    {
        metadata = Inspect(bytes);
        long frames = checked((long)Math.Ceiling(metadata.Seconds * sampleRate));
        double loopTime = loopPolicy switch
        {
            MidiLoopPolicy.FirstCc111 => metadata.LoopMarkers.FirstOrDefault()?.Seconds ?? 0,
            MidiLoopPolicy.LastCc111 => metadata.LoopMarkers.LastOrDefault()?.Seconds ?? 0,
            MidiLoopPolicy.FirstEvent => metadata.FirstEventSeconds,
            _ => 0
        };
        long loopFrame = Math.Clamp((long)Math.Round(loopTime * sampleRate), 0, Math.Max(0, frames - 1));
        if (soundFont is null) return AudioClip.Silence(sampleRate, frames, loopFrame);
        var synth = MidiSynthesis.Create(soundFont, sampleRate);
        using var stream = new MemoryStream(bytes, writable: false);
        var sequencer = new MidiFileSequencer(synth);
        sequencer.Play(new MidiFile(stream), false);
        var samples = new float[checked((int)(frames * 2))];
        sequencer.RenderInterleaved(samples);
        return AudioClip.TakeOwnership(sampleRate, 2, samples, loopFrame);
    }

    /// <summary>SMF type 0/1 tempo map. CC111 values are preserved, not interpreted as controller gain.</summary>
    public static MidiMetadata Inspect(ReadOnlySpan<byte> bytes) => Inspect(bytes, null);
    private static MidiMetadata Inspect(ReadOnlySpan<byte> bytes, List<StateEvent>? stateEvents)
    {
        if (bytes.Length < 14 || !bytes[..4].SequenceEqual("MThd"u8)) throw new InvalidDataException("Missing MIDI header.");
        int header = U32(bytes, 4), format = U16(bytes, 8), tracks = U16(bytes, 10), ppqn = U16(bytes, 12);
        if (header < 6 || header > bytes.Length - 8 || format is not (0 or 1) || tracks == 0 || ppqn == 0 || (ppqn & 0x8000) != 0)
            throw new NotSupportedException("Expected SMF type 0/1 with PPQN timing.");
        var tempos = new List<(long Tick, int Value)>();
        var markers = new List<(int Track, long Tick, int Channel, int Value)>();
        var events = stateEvents is null ? null : new List<(long Tick, int Status, int A, int B)>();
        long lastTick = 0, firstTick = long.MaxValue;
        int firstStatus = 0;
        bool hasVolumeControl = false;
        int p = 8 + header;
        for (int track = 0; track < tracks; track++)
        {
            if (p > bytes.Length - 8 || !bytes.Slice(p, 4).SequenceEqual("MTrk"u8)) throw new InvalidDataException("Missing MIDI track.");
            int length = U32(bytes, p + 4); p += 8;
            if (length > bytes.Length - p) throw new InvalidDataException("Truncated MIDI track.");
            var data = bytes.Slice(p, length); p += length;
            long tick = 0;
            int pos = 0, running = 0;
            while (pos < data.Length)
            {
                tick = checked(tick + Vlq(data, ref pos));
                int first = Take(data, ref pos), status;
                if (first >= 128) status = first;
                else { status = running; pos--; }
                if (status < 128) throw new InvalidDataException("Missing MIDI running status.");
                if (tick < firstTick) { firstTick = tick; firstStatus = status; }
                if (status == 255)
                {
                    int type = Take(data, ref pos), size = Vlq(data, ref pos);
                    if (size > data.Length - pos) throw new InvalidDataException("Truncated MIDI meta event.");
                    if (type == 0x51)
                    {
                        if (size != 3) throw new InvalidDataException("Invalid MIDI tempo.");
                        int tempo = data[pos] << 16 | data[pos + 1] << 8 | data[pos + 2];
                        if (tempo == 0) throw new InvalidDataException("Zero MIDI tempo.");
                        tempos.Add((tick, tempo));
                    }
                    pos += size;
                    if (type == 0x2f) break;
                }
                else if (status is 0xf0 or 0xf7)
                {
                    running = 0;
                    int size = Vlq(data, ref pos);
                    if (size > data.Length - pos) throw new InvalidDataException("Truncated MIDI system event.");
                    pos += size;
                }
                else
                {
                    if (status >= 0xf0) throw new InvalidDataException("Unsupported MIDI status.");
                    running = status;
                    int a = Take(data, ref pos), b = (status & 0xf0) is 0xc0 or 0xd0 ? 0 : Take(data, ref pos);
                    if ((a | b) >= 128) throw new InvalidDataException("Invalid MIDI data byte.");
                    if ((status & 0xf0) == 0xb0 && a == 111) markers.Add((track, tick, status & 15, b));
                    if ((status & 0xf0) == 0xb0 && a == 7) hasVolumeControl = true;
                    events?.Add((tick, status, a, b));
                }
            }
            lastTick = Math.Max(lastTick, tick);
        }
        var sortedTempos = tempos.OrderBy(t => t.Tick).ToArray();
        double Seconds(long target)
        {
            long current = 0;
            int tempo = 500000;
            double seconds = 0;
            foreach (var change in sortedTempos)
            {
                if (change.Tick > target) break;
                seconds += (change.Tick - current) * (double)tempo / ppqn / 1_000_000;
                current = change.Tick; tempo = change.Value;
            }
            return seconds + (target - current) * (double)tempo / ppqn / 1_000_000;
        }
        if (events is not null)
            stateEvents!.AddRange(events.OrderBy(e => e.Tick).Select(e => new StateEvent((long)(Seconds(e.Tick) * TimeSpan.TicksPerSecond), e.Status, e.A, e.B)));
        return new(format, tracks, ppqn, Seconds(lastTick), markers.OrderBy(m => m.Tick)
            .Select(m => new MidiLoopMarker(m.Track, m.Tick, m.Channel, m.Value, Seconds(m.Tick))).ToArray())
        // The native loader inserts zero-time CC7 events before the first note when no CC7 exists.
        { FirstEventSeconds = firstTick == long.MaxValue || !hasVolumeControl && firstStatus < 0xb0 ? 0 : Seconds(firstTick) };
    }

    private static int U16(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt16BigEndian(b[p..]);
    private static int U32(ReadOnlySpan<byte> b, int p) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(b[p..]));
    private static int Take(ReadOnlySpan<byte> b, ref int p) => p < b.Length ? b[p++] : throw new InvalidDataException("Truncated MIDI event.");
    private static int Vlq(ReadOnlySpan<byte> b, ref int p)
    {
        int value = 0;
        for (int i = 0; i < 4; i++) { int x = Take(b, ref p); value = value << 7 | (x & 127); if (x < 128) return value; }
        throw new InvalidDataException("Overlong MIDI variable integer.");
    }
}
