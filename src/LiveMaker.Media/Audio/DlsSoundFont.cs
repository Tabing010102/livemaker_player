using System.Buffers.Binary;
using System.Text;
using MeltySynth;

namespace LiveMaker.Media.Audio;

public sealed record DlsInstrumentInfo(string Name, int Bank, int Program, bool Percussion, int Regions);
public sealed record DlsConversionInfo(IReadOnlyList<DlsInstrumentInfo> Instruments, int Waves, int Regions,
    int SoundFontBytes, IReadOnlyList<string> Approximations);

/// <summary>Reads RIFF DLS instruments and builds a private, in-memory SF2 for MeltySynth.</summary>
public static class DlsSoundFont
{
    private sealed record Chunk(string Id, int Offset, int Length, string? Form);
    private readonly record struct Connection(ushort Source, ushort Control, ushort Destination, ushort Transform, int Scale);
    private sealed record Sample(int Root, int Tune, double Gain, int Start, int Length, int LoopType);
    private sealed record Wave(byte[] Pcm, int Rate, Sample Sample);
    private sealed record Region(int Low, int High, int VelocityLow, int VelocityHigh, int Group, int Wave,
        Sample Sample, Connection[] Art);
    private sealed record Instrument(DlsInstrumentInfo Info, Region[] Regions);

    public static SoundFont Load(Stream input, out DlsConversionInfo info)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var copy = new MemoryStream(); input.CopyTo(copy);
        byte[] bytes = copy.ToArray();
        var reader = new Reader(bytes);
        var (instruments, waves) = reader.Read();
        byte[] sf2 = Write(instruments, waves, reader.Notices);
        using var stream = new MemoryStream(sf2, false);
        var font = new SoundFont(stream);
        MidiSynthesis.RegisterDls(font);
        info = new(instruments.Select(i => i.Info).ToArray(), waves.Length, instruments.Sum(i => i.Regions.Length),
            sf2.Length, reader.Notices.Order(StringComparer.Ordinal).ToArray());
        return font;
    }

    private sealed class Reader(byte[] data)
    {
        public HashSet<string> Notices { get; } = new(StringComparer.Ordinal);
        private int I32(int p) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p, 4));
        private int U16(int p) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p, 2));
        private string Four(int p) => Encoding.ASCII.GetString(data, p, 4);
        private Chunk[] Children(int start, int end)
        {
            var result = new List<Chunk>();
            while (start < end)
            {
                if (end - start < 8) throw new InvalidDataException("Truncated DLS chunk header.");
                int size = I32(start + 4), p = start + 8;
                if (size < 0 || size > end - p) throw new InvalidDataException("Invalid DLS chunk size.");
                string id = Four(start);
                if (id is "LIST" or "RIFF" && size < 4) throw new InvalidDataException("Missing DLS list type.");
                result.Add(new(id, p, size, id is "LIST" or "RIFF" ? Four(p) : null));
                start = checked(p + size + (size & 1));
                if (start > end) throw new InvalidDataException("Missing DLS chunk padding.");
            }
            return result.ToArray();
        }
        private Chunk[] Children(Chunk c) => Children(c.Offset + 4, c.Offset + c.Length);
        private static Chunk Required(Chunk[] chunks, string id, int min) => chunks.FirstOrDefault(c => c.Id == id && c.Length >= min)
            ?? throw new InvalidDataException($"Missing or truncated DLS {id}.");
        private static Chunk List(Chunk[] chunks, string form) => chunks.FirstOrDefault(c => c.Form == form)
            ?? throw new InvalidDataException($"Missing DLS {form} list.");
        private string Name(Chunk[] chunks, string fallback)
        {
            var list = chunks.FirstOrDefault(c => c.Form == "INFO");
            var name = list is null ? null : Children(list).FirstOrDefault(c => c.Id == "INAM");
            return name is null ? fallback : Encoding.Latin1.GetString(data, name.Offset, name.Length).TrimEnd('\0');
        }
        private Sample? SampleInfo(Chunk[] chunks)
        {
            var c = chunks.FirstOrDefault(c => c.Id == "wsmp");
            if (c is null) return null;
            if (c.Length < 20) throw new InvalidDataException("Truncated DLS wsmp.");
            int p = c.Offset, size = I32(p), loops = I32(p + 16);
            if (size < 20 || size > c.Length || loops is < 0 or > 1) throw new NotSupportedException("Unsupported DLS sample loop layout.");
            int start = 0, length = 0, type = 0;
            if (loops != 0)
            {
                if (c.Length - size < 16 || I32(p + size) < 16) throw new InvalidDataException("Truncated DLS sample loop.");
                type = I32(p + size + 4); start = I32(p + size + 8); length = I32(p + size + 12);
                if (type is not (0 or 1) || start < 0 || length < 1) throw new InvalidDataException("Invalid DLS sample loop.");
            }
            int root = U16(p + 4);
            if (root > 127) throw new InvalidDataException("Invalid DLS unity note.");
            return new(root, (short)U16(p + 6), I32(p + 8) / 65536.0, start, length, type);
        }
        private Connection[] Art(Chunk[] chunks)
        {
            // DLS2 articulation overrides its DLS1 fallback, never adds it twice.
            var lists = chunks.Where(c => c.Form == "lar2").ToArray();
            if (lists.Length == 0) lists = chunks.Where(c => c.Form == "lart").ToArray();
            var connections = new List<Connection>();
            foreach (var list in lists)
                foreach (var c in Children(list))
                {
                    if (c.Id == "cdl ") throw new NotSupportedException("Conditional DLS articulation is not supported.");
                    if (c.Id is not ("art1" or "art2")) continue;
                    if (c.Length < 8) throw new InvalidDataException("Truncated DLS articulation.");
                    int size = I32(c.Offset), count = I32(c.Offset + 4);
                    if (size < 8 || size > c.Length || count < 0 || count > (c.Length - size) / 12)
                        throw new InvalidDataException("Invalid DLS connection count.");
                    for (int i = 0, p = c.Offset + size; i < count; i++, p += 12)
                        connections.Add(new((ushort)U16(p), (ushort)U16(p + 2), (ushort)U16(p + 4), (ushort)U16(p + 6), I32(p + 8)));
                }
            return connections.ToArray();
        }
        public (Instrument[], Wave[]) Read()
        {
            if (data.Length < 12 || Four(0) != "RIFF" || Four(8) != "DLS " || I32(4) != data.Length - 8)
                throw new InvalidDataException("Expected a complete RIFF DLS collection.");
            var root = Children(12, data.Length);
            if (root.Any(c => c.Id == "cdl ")) throw new NotSupportedException("Conditional DLS collections are not supported.");
            var pool = List(root, "wvpl");
            var waveChunks = Children(pool).Where(c => c.Form == "wave").ToArray();
            var waves = new List<Wave>(); var offsets = new Dictionary<int, int>();
            foreach (var w in waveChunks)
            {
                var chunks = Children(w); var fmt = Required(chunks, "fmt ", 16); var pcm = Required(chunks, "data", 2);
                int p = fmt.Offset, bits = U16(p + 14), rate = I32(p + 4);
                if (U16(p) != 1 || U16(p + 2) != 1 || bits is not (8 or 16) || rate is < 1 or > 384000 || pcm.Length % (bits / 8) != 0)
                    throw new NotSupportedException("DLS waves must be mono PCM8/16.");
                byte[] samples;
                if (bits == 16) samples = data.AsSpan(pcm.Offset, pcm.Length).ToArray();
                else
                {
                    samples = new byte[checked(pcm.Length * 2)];
                    for (int n = 0; n < pcm.Length; n++) BinaryPrimitives.WriteInt16LittleEndian(samples.AsSpan(n * 2), (short)((data[pcm.Offset + n] - 128) << 8));
                }
                offsets.Add(w.Offset - 8 - (pool.Offset + 4), waves.Count);
                waves.Add(new(samples, rate, SampleInfo(chunks) ?? new(60, 0, 0, 0, 0, 0)));
            }
            var ptbl = Required(root, "ptbl", 8); int cb = I32(ptbl.Offset), count = I32(ptbl.Offset + 4);
            if (cb < 8 || cb > ptbl.Length || count < 0 || count > (ptbl.Length - cb) / 4) throw new InvalidDataException("Invalid DLS wave pool table.");
            int[] cues = new int[count];
            for (int i = 0; i < count; i++)
                if (!offsets.TryGetValue(I32(ptbl.Offset + cb + i * 4), out cues[i])) throw new InvalidDataException("DLS pool cue does not identify a wave.");
            var instruments = new List<Instrument>();
            foreach (var ins in Children(List(root, "lins")).Where(c => c.Form == "ins "))
            {
                var chunks = Children(ins); var header = Required(chunks, "insh", 12); int bank = I32(header.Offset + 4), program = I32(header.Offset + 8);
                if (program is < 0 or > 127) throw new InvalidDataException("Invalid DLS program.");
                var global = Art(chunks); var regions = new List<Region>();
                foreach (var r in Children(List(chunks, "lrgn")).Where(c => c.Form is "rgn " or "rgn2"))
                {
                    var rc = Children(r); var rh = Required(rc, "rgnh", 12); var link = Required(rc, "wlnk", 12);
                    if (rc.Any(c => c.Id == "cdl ")) throw new NotSupportedException("Conditional DLS regions are not supported.");
                    int p = rh.Offset, low = U16(p), high = U16(p + 2), vl = U16(p + 4), vh = U16(p + 6), cue = I32(link.Offset + 8);
                    if (low > high || high > 127 || vl > vh || vh > 127 || (uint)cue >= cues.Length) throw new InvalidDataException("Invalid DLS region range or cue.");
                    int wave = cues[cue]; var sample = SampleInfo(rc) ?? waves[wave].Sample;
                    if (sample.Start > waves[wave].Pcm.Length / 2 - sample.Length) throw new InvalidDataException("DLS sample loop exceeds wave.");
                    // A region's connection overrides the matching instrument connection.
                    var merged = global.Concat(Art(rc)).GroupBy(c => (c.Source, c.Control, c.Destination)).Select(g => g.Last()).ToArray();
                    regions.Add(new(low, high, vl, vh, U16(p + 10), wave, sample, merged));
                }
                if (regions.Count != I32(header.Offset) || regions.Count == 0) throw new InvalidDataException("DLS region count mismatch.");
                if ((bank & 127) != 0) Notices.Add("DLS bank LSB is not selectable by MeltySynth; MSB is used.");
                instruments.Add(new(new(Name(chunks, $"DLS {program}"), (bank >> 8) & 127, program, bank < 0, regions.Count), regions.ToArray()));
            }
            if (instruments.Count != I32(Required(root, "colh", 4).Offset) || waves.Count == 0) throw new InvalidDataException("DLS collection count mismatch.");
            return (instruments.ToArray(), waves.ToArray());
        }
    }

    private static byte[] Write(Instrument[] instruments, Wave[] waves, HashSet<string> notices)
    {
        var phdr = new Table(); var pbag = new Table(); var pgen = new Table(); var inst = new Table(); var ibag = new Table(); var igen = new Table(); var shdr = new Table(); var smpl = new Table();
        int[] starts = new int[waves.Length];
        for (int i = 0; i < waves.Length; i++) { starts[i] = smpl.Length / 2; smpl.Writer.Write(waves[i].Pcm); smpl.Writer.Write(new byte[92]); }
        int sampleId = 0, instrumentId = 0;
        foreach (var instrument in instruments)
        {
            phdr.Name(instrument.Info.Name); phdr.U16(instrument.Info.Program); phdr.U16(instrument.Info.Percussion ? 128 : instrument.Info.Bank);
            phdr.U16(pbag.Length / 4); phdr.Writer.Write(new byte[12]);
            foreach (var region in instrument.Regions)
            {
                pbag.Bag(pgen.Length / 4); pgen.Gen(41, instrumentId++);
                inst.Name(instrument.Info.Name); inst.U16(ibag.Length / 4);
                ibag.Bag(igen.Length / 4);
                var generators = Generators(region, notices);
                foreach (var g in generators.OrderBy(g => g.Key)) igen.Gen(g.Key, g.Value);
                bool velocityScaling = region.Art.Any(c => c.Source == 2 && c.Control == 0 && c.Scale != 0 && c.Destination is 0x206 or 0x30a);
                if (velocityScaling) notices.Add("Velocity-to-attack uses eight-velocity regions (midpoint, at most 4/127 of the connection scale).");
                for (int low = region.VelocityLow; low <= region.VelocityHigh;)
                {
                    int high = velocityScaling ? Math.Min(region.VelocityHigh, low + 7) : region.VelocityHigh;
                    ibag.Bag(igen.Length / 4);
                    igen.Gen(43, region.Low | region.High << 8); igen.Gen(44, low | high << 8);
                    if (velocityScaling)
                        foreach (int dest in new[] { 0x206, 0x30a })
                        {
                            var c = region.Art.FirstOrDefault(c => c.Source == 2 && c.Control == 0 && c.Destination == dest);
                            if (c.Scale == 0) continue;
                            int gen = dest == 0x206 ? 34 : 26;
                            igen.Gen(gen, Rounded(generators.GetValueOrDefault(gen, -12000) + c.Scale / 65536.0 * ((low + high) / 2.0) / 127));
                        }
                    igen.Gen(53, sampleId); low = high + 1;
                }
                var wave = waves[region.Wave]; int start = starts[region.Wave], end = start + wave.Pcm.Length / 2;
                shdr.Name($"Wave {region.Wave}"); shdr.Writer.Write(start); shdr.Writer.Write(end);
                shdr.Writer.Write(start + region.Sample.Start); shdr.Writer.Write(region.Sample.Length == 0 ? end : start + region.Sample.Start + region.Sample.Length);
                shdr.Writer.Write(wave.Rate); shdr.Writer.Write((byte)region.Sample.Root); shdr.Writer.Write((sbyte)0); shdr.U16(0); shdr.U16(1); sampleId++;
            }
        }
        phdr.Name("EOP"); phdr.U16(0); phdr.U16(0); phdr.U16(pbag.Length / 4); phdr.Writer.Write(new byte[12]);
        pbag.Bag(pgen.Length / 4); pgen.Gen(0, 0);
        inst.Name("EOI"); inst.U16(ibag.Length / 4); ibag.Bag(igen.Length / 4); igen.Gen(0, 0);
        shdr.Name("EOS"); shdr.Writer.Write(new byte[26]);
        return Riff("RIFF", "sfbk", [
            Riff("LIST", "INFO", [ChunkBytes("ifil", [2, 0, 1, 0]), ChunkBytes("isng", "EMU8000\0"u8.ToArray()), ChunkBytes("INAM", "Private DLS conversion\0\0"u8.ToArray())]),
            Riff("LIST", "sdta", [ChunkBytes("smpl", smpl.Bytes)]),
            Riff("LIST", "pdta", [ChunkBytes("phdr", phdr.Bytes), ChunkBytes("pbag", pbag.Bytes), ChunkBytes("pmod", new byte[10]), ChunkBytes("pgen", pgen.Bytes),
                ChunkBytes("inst", inst.Bytes), ChunkBytes("ibag", ibag.Bytes), ChunkBytes("imod", new byte[10]), ChunkBytes("igen", igen.Bytes), ChunkBytes("shdr", shdr.Bytes)])]);
    }

    private static Dictionary<int, int> Generators(Region r, HashSet<string> notices)
    {
        // DLS gains are signed 16.16 centibels. MeltySynth applies 0.4 * SF2 attenuation.
        var g = new Dictionary<int, int> { [48] = Rounded(-r.Sample.Gain / .4), [52] = r.Sample.Tune,
            [54] = r.Sample.Length == 0 ? 0 : r.Sample.LoopType == 1 ? 3 : 1, [57] = r.Group };
        var direct = new Dictionary<int, int> { [3] = 52, [4] = 17, [0x104] = 22, [0x105] = 21, [0x114] = 24, [0x115] = 23,
            [0x206] = 34, [0x207] = 36, [0x209] = 38, [0x20b] = 33, [0x20c] = 35,
            [0x30a] = 26, [0x30b] = 28, [0x30d] = 30, [0x30f] = 25, [0x310] = 27, [0x500] = 8, [0x501] = 9, [0x80] = 15, [0x81] = 16 };
        foreach (var c in r.Art)
        {
            if ((c.Source != 0 || c.Control != 0) && c.Scale == 0) continue;
            double value = c.Scale / 65536.0;
            if (c.Source == 0 && c.Control == 0 && c.Transform == 0)
            {
                if (direct.TryGetValue(c.Destination, out int gen)) g[gen] = Rounded(value + (gen == 52 ? r.Sample.Tune : 0));
                else if (c.Destination == 1) g[48] = Rounded(-(r.Sample.Gain + value) / .4);
                else if (c.Destination == 0x20a) g[37] = Rounded(value <= 0 ? 1440 : -200 * Math.Log10(Math.Min(1000, value) / 1000));
                else if (c.Destination == 0x30e) g[29] = Rounded(1000 - value);
                // gm.dls contains obsolete integer copies of pan and sustain alongside the standard destinations.
                else if (c.Destination is not (2 or 0x208 or 0x30c)) notices.Add($"Unmapped DLS constant destination 0x{c.Destination:X4}.");
            }
            else if (c.Control == 0 && c.Transform == 0 && c.Source is 1 or 5 or 9 && c.Destination is 1 or 3 or 0x500)
            {
                int gen = (c.Source, c.Destination) switch { (1, 3) => 5, (1, 1) => 13, (1, 0x500) => 10, (5, 3) => 7, (5, 0x500) => 11, (9, 3) => 6, _ => -1 };
                if (gen >= 0)
                {
                    g[gen] = Rounded(gen == 13 ? Math.Abs(value) : value);
                    if (gen == 13 && value < 0) notices.Add("Negative LFO gain depth uses positive depth; tremolo phase differs.");
                }
                else notices.Add($"Unmapped DLS modulation {c.Source:X4}/{c.Destination:X4}.");
            }
            else if (c.Source == 2 && c.Control == 0 && c.Transform == 0 && c.Destination is 0x206 or 0x30a) { }
            else if (c.Source == 3 && c.Control == 0 && c.Transform == 0 && c.Destination is 0x207 or 0x30b or 0x20c or 0x310) { }
            else if (c.Source == 2 && c.Control == 0 && c.Destination == 1 && c.Transform == 1)
                notices.Add("Concave velocity-to-gain uses MeltySynth's built-in note velocity response.");
            else if (c.Source == 1 && c.Control == 0x81 && c.Destination == 3)
                notices.Add("CC1 vibrato uses MeltySynth's fixed 50-cent depth instead of the DLS connection depth.");
            else notices.Add($"Unmapped DLS connection {c.Source:X4}/{c.Control:X4}/{c.Destination:X4}/{c.Transform:X4}.");
        }
        // SF2 key scaling is timecents * (60-key), DLS is scale * key/127.
        foreach (var c in r.Art.Where(c => c.Source == 3 && c.Control == 0 && c.Transform == 0))
        {
            var pair = c.Destination switch { 0x207 => (36, 40), 0x30b => (28, 32), 0x20c => (35, 39), 0x310 => (27, 31), _ => (-1, -1) };
            if (pair.Item1 < 0) continue;
            double slope = c.Scale / 65536.0 / 127;
            g[pair.Item1] = Rounded(g.GetValueOrDefault(pair.Item1, -12000) + slope * 60);
            g[pair.Item2] = Rounded(-slope);
        }
        // DLS1 uses the same oscillator for intrinsic LFO and CC1 vibrato.
        if (!g.ContainsKey(24)) g[24] = g.GetValueOrDefault(22, -851);
        if (!g.ContainsKey(23)) g[23] = g.GetValueOrDefault(21, -12000);
        return g;
    }
    private static int Rounded(double n) => (int)Math.Clamp(Math.Round(n), short.MinValue, short.MaxValue);
    private sealed class Table
    {
        private readonly MemoryStream stream = new();
        public BinaryWriter Writer { get; }
        public Table() => Writer = new(stream, Encoding.ASCII, true);
        public int Length => checked((int)stream.Length);
        public byte[] Bytes => stream.ToArray();
        public void U16(int n) => Writer.Write(checked((ushort)n));
        public void Gen(int op, int value) { U16(op); Writer.Write(unchecked((ushort)value)); }
        public void Bag(int generator) { U16(generator); U16(0); }
        public void Name(string name) { byte[] b = new byte[20]; Encoding.ASCII.GetBytes(name.AsSpan(0, Math.Min(19, name.Length)), b); Writer.Write(b); }
    }
    private static byte[] ChunkBytes(string id, byte[] payload)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes(id)); writer.Write(payload.Length); writer.Write(payload);
        if ((payload.Length & 1) != 0) writer.Write((byte)0);
        return stream.ToArray();
    }
    private static byte[] Riff(string id, string type, byte[][] chunks) => ChunkBytes(id, [.. Encoding.ASCII.GetBytes(type), .. chunks.SelectMany(c => c)]);
}
