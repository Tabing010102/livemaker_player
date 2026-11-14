using System.Text;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;

namespace LiveMaker.Core.Verification;

/// <summary>Minimal authored image-track fixture writer, deliberately independent of the reader.</summary>
public static class VerificationCinemaWriter
{
    public static byte[] Particles(bool motion, bool repeat)
    {
        using var output = new MemoryStream(); using var w = new BinaryWriter(output, Encoding.ASCII, true);
        w.Write("LiveCinema112"u8); w.Write(200); w.Write(240); w.Write(-1); w.Write((byte)0); w.Write(0); w.Write(0); w.Write(0); w.Write(1);
        w.Write((byte)6); w.Write(-1); w.Write(240); w.Write(0); w.Write(0); w.Write(1); w.Write(0); w.Write(new byte[3]);
        string source = motion ? "particle.lmt" : "particle.gal"; w.Write(source.Length); w.Write(Encoding.ASCII.GetBytes(source));
        w.Write((byte)1); w.Write(0);
        foreach (int value in new[] { 40, 40, 0, 0, 100, 0, 100, 0, 80, 0, 80, 0 }) w.Write(value);
        w.Write((byte)0); w.Write((byte)0);
        foreach (double value in new[] { 1.5, 2.0, 2.0, 1.5, 2.0, 2.0 }) w.Write(value);
        for (int i = 0; i < 4; i++) w.Write(0); w.Write((byte)0); w.Write((byte)0);
        foreach (int value in new[] { 200, 200, 240, 240 }) w.Write(value);
        for (int i = 0; i < 8; i++) w.Write(0); w.Write((byte)0); w.Write((byte)0);
        w.Write(255); w.Write(255); w.Write(repeat);
        var bytes = output.ToArray(); _ = LcmReader.Read(bytes); return bytes;
    }

    public static byte[] Images(bool motion, bool named)
    {
        using var output = new MemoryStream(); using var w = new BinaryWriter(output, Encoding.ASCII, true);
        w.Write(Encoding.ASCII.GetBytes((motion ? "LiveMotion" : "LiveCinema") + (named ? "113" : "112")));
        w.Write(motion ? 12 : 280); w.Write(motion ? 12 : 200); w.Write(0); w.Write((byte)(motion ? 1 : 0)); w.Write(0); w.Write(0); w.Write(0); w.Write(named ? 2 : 1);
        void Text(string value) { w.Write(value.Length); w.Write(Encoding.ASCII.GetBytes(value)); }
        void Point(int x, int y) { w.Write(x); w.Write(y); }
        for (int i = 0; i < (named ? 2 : 1); i++)
        {
            w.Write((byte)0); w.Write(i - 1); w.Write(motion ? 30 : 60); w.Write(i); w.Write(i == 0 ? 0 : 999); w.Write(0); w.Write(0); w.Write(new byte[3]);
            if (named) Text(i == 0 ? "chara" : "follow");
            Point(0, 0); Point(i == 0 ? 0 : 90, 0); Point(motion ? 0 : 90 + i * 90, 0); w.Write((byte)0); w.Write((byte)0);
            w.Write(0.0); w.Write(0.0); w.Write(1.0); w.Write(1.0); w.Write((byte)0);
            w.Write(255); w.Write(255); w.Write((byte)0);
            for (int p = 0; p < 4; p++) Point(0, 0); w.Write((byte)0); w.Write((byte)0);
            w.Write(1.0); w.Write(1.0); w.Write((byte)0); Point(0, 0); Point(0, 0); Text(motion ? "dot.gal" : "color.gal");
        }
        var bytes = output.ToArray();
        CinemaDocument check = motion ? LmtReader.Read(bytes) : LcmReader.Read(bytes);
        if (check.Tracks.Count != (named ? 2 : 1) || (named && check.GetStartFrame(1) != 60)) throw new InvalidDataException("Invalid authored cinema fixture.");
        return bytes;
    }
}
