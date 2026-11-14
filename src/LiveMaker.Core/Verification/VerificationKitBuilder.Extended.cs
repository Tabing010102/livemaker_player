using System.Text;
using LiveMaker.Core.Formats.Gal;

namespace LiveMaker.Core.Verification;

public static partial class VerificationKitBuilder
{
    private static void AddExtendedAssets(Dictionary<string, byte[]> files)
    {
        files.Add("named.lcm", VerificationCinemaWriter.Images(false, true));
        files.Add("particle.lmt", VerificationCinemaWriter.Images(true, false));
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
        foreach (string name in new[] { "map.gal", "map-hover.gal", "heavy.gal" })
        {
            int width = name == "heavy.gal" ? 2048 : 300, height = name == "heavy.gal" ? 2048 : 220;
            var pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                int p = (y * width + x) * 4; bool hover = name == "map-hover.gal";
                pixels[p] = (byte)(hover ? 240 : 40 + x % 150); pixels[p + 1] = (byte)(40 + y % 150); pixels[p + 2] = (byte)(hover ? 40 : 180); pixels[p + 3] = 255;
            }
            files.Add(name, GalEncoder.Encode(new(width, height, pixels)));
        }
    }
}
