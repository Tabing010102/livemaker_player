using System.Text;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;

namespace LiveMaker.Core.Verification;

/// <summary>Minimal authored image-track fixture writer, deliberately independent of the reader.</summary>
public static class VerificationCinemaWriter
{
    public static byte[] Images(bool motion, bool named)
    {
        using var output = new MemoryStream(); using var w = new BinaryWriter(output, Encoding.ASCII, true);
        w.Write(Encoding.ASCII.GetBytes((motion ? "LiveMotion" : "LiveCinema") + (named ? "113" : "112")));
        w.Write(motion ? 12 : 280); w.Write(motion ? 12 : 200); w.Write(0); w.Write((byte)0); w.Write(0); w.Write(0); w.Write(0); w.Write(named ? 2 : 1);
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
