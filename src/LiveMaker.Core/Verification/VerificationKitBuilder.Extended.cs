using System.Text;
using System.Buffers.Binary;
using LiveMaker.Core.Formats.Gal;

namespace LiveMaker.Core.Verification;

public static partial class VerificationKitBuilder
{
    private static void AddExtendedAssets(Dictionary<string, byte[]> files)
    {
        files.Add("named.lcm", VerificationCinemaWriter.Images(false, true));
        files.Add("particle.lmt", VerificationCinemaWriter.Images(true, false));
        foreach (bool motion in new[] { false, true }) foreach (bool repeat in new[] { false, true })
            files.Add($"particle-{(motion ? "lmt" : "gal")}-{(repeat ? "repeat" : "once")}.lcm", VerificationCinemaWriter.Particles(motion, repeat));
        files.Add("midi-state.mid", MidiStateProbe());
        files.Add("particle.gal", ConfirmationAnimation(files["dot.gal"]));
        using (var stream = new MemoryStream())
        {
            using var writer = new BinaryWriter(stream, Encoding.ASCII, true);
            writer.Write(3);
            void Name(string name) { writer.Write(name.Length); writer.Write(Encoding.ASCII.GetBytes(name)); }
            Name("rectangle"); writer.Write((byte)0); foreach (int n in new[] { 10, 10, 130, 110 }) writer.Write(n);
            Name("ellipse"); writer.Write((byte)1); foreach (int n in new[] { 80, 40, 230, 170 }) writer.Write(n);
            Name("concave"); writer.Write((byte)2); writer.Write(6);
            foreach (int n in new[] { 10, 140, 70, 140, 70, 180, 150, 180, 150, 210, 10, 210 }) writer.Write(n);
            files.Add("regions.map", stream.ToArray());
        }
        byte[] SingleRectangle(string name, byte[] nameBytes)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.ASCII, true);
            writer.Write(1); writer.Write(nameBytes.Length); writer.Write(nameBytes); writer.Write((byte)0);
            foreach (int n in new[] { 0, 0, 299, 219 }) writer.Write(n);
            return stream.ToArray();
        }
        files.Add("regions-map-large.map", SingleRectangle("large", Encoding.ASCII.GetBytes("large")));
        files.Add("regions-map-short.map", SingleRectangle("x", Encoding.ASCII.GetBytes("x")));
        files.Add("regions-map-utf8.map", SingleRectangle("区域", Encoding.UTF8.GetBytes("区域")));
        foreach (string name in new[] { "map.gal", "map-hover.gal", "heavy.gal" })
        {
            int width = name == "heavy.gal" ? 2048 : 300, height = name == "heavy.gal" ? 2048 : 220;
            var pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                int p = (y * width + x) * 4; bool hover = name == "map-hover.gal";
                pixels[p] = (byte)(hover ? 240 : 40 + x % 150); pixels[p + 1] = (byte)(40 + y % 150); pixels[p + 2] = (byte)(hover ? 40 : 180); pixels[p + 3] = 255;
                if (name == "map.gal")
                {
                    bool rectangle = x is >= 10 and <= 130 && y is >= 10 and <= 110;
                    bool ellipse = (x - 155.0) * (x - 155) / (75 * 75) + (y - 105.0) * (y - 105) / (65 * 65) <= 1;
                    bool polygon = x is >= 10 and <= 70 && y is >= 140 and <= 210 || x is >= 70 and <= 150 && y is >= 180 and <= 210;
                    pixels[p] = (byte)(rectangle ? 230 : polygon ? 170 : 30);
                    pixels[p + 1] = (byte)(ellipse ? 200 : rectangle ? 100 : 30);
                    pixels[p + 2] = (byte)(polygon ? 220 : ellipse ? 180 : 30);
                }
            }
            files.Add(name, GalEncoder.Encode(new(width, height, pixels)));
        }
    }

    private static byte[] MidiStateProbe()
    {
        using var track = new MemoryStream();
        void Event(int delta, params byte[] data)
        {
            Span<byte> value = stackalloc byte[4]; int p = 3; value[p] = (byte)(delta & 127);
            while ((delta >>= 7) != 0) value[--p] = (byte)((delta & 127) | 128);
            track.Write(value[p..]); track.Write(data);
        }
        Event(0, 0xff, 0x51, 3, 7, 0xa1, 0x20); Event(0, 0xc0, 48);
        Event(0, 0xb0, 7, 96); Event(0, 0xb0, 11, 88); Event(0, 0xb0, 64, 127);
        Event(0, 0xb0, 101, 0); Event(0, 0xb0, 100, 0); Event(0, 0xb0, 6, 12); Event(0, 0xb0, 38, 0);
        Event(0, 0xe0, 0, 72); Event(0, 0xb0, 91, 127); Event(0, 0xb0, 93, 127);
        Event(0, 0x90, 60, 90); Event(1920, 0xb0, 111, 0); // 2s loop marker, sustained note spans the midpoint.
        Event(2880, 0x80, 60, 0); Event(0, 0xb0, 64, 0); Event(0, 0x90, 67, 90); // New note at 5s.
        Event(1920, 0x80, 67, 0); Event(960, 0xff, 0x2f, 0);
        using var output = new MemoryStream(); output.Write("MThd"u8); output.Write([0, 0, 0, 6, 0, 0, 0, 1, 1, 0xe0]); output.Write("MTrk"u8);
        Span<byte> length = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(length, checked((int)track.Length)); output.Write(length);
        track.Position = 0; track.CopyTo(output); return output.ToArray();
    }
}
