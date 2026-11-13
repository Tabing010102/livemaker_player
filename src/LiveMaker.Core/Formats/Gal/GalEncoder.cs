using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Core.Formats.Gal;

public static class GalEncoder
{
    /// <summary>Writes a single-frame, lossless GaleX200 image with separate BGR and alpha planes.</summary>
    public static byte[] Encode(RgbaImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        int stride = GalDecoder.Stride(image.Width, 24), alphaStride = GalDecoder.Stride(image.Width, 8);
        var bgr = new byte[stride * image.Height];
        var alpha = new byte[alphaStride * image.Height];
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                int s = (y * image.Width + x) * 4, d = y * stride + x * 3;
                bgr[d] = image.Pixels[s + 2]; bgr[d + 1] = image.Pixels[s + 1]; bgr[d + 2] = image.Pixels[s];
                alpha[y * alphaStride + x] = image.Pixels[s + 3];
            }
        var root = new XElement("Frames", new XAttribute("Version", 200), new XAttribute("Width", image.Width),
            new XAttribute("Height", image.Height), new XAttribute("Bpp", 24), new XAttribute("Count", 1),
            new XAttribute("SyncPal", 0), new XAttribute("Randomized", 0), new XAttribute("CompType", 0),
            new XAttribute("CompLevel", 0), new XAttribute("BGColor", 0), new XAttribute("BlockWidth", 0),
            new XAttribute("BlockHeight", 0), new XAttribute("NotFillBG", 1),
            new XElement("Frame", new XAttribute("Name", "Frame1"), new XAttribute("TransColor", -1),
                new XAttribute("Delay", 0), new XAttribute("Disposal", 2),
                new XElement("Layers", new XAttribute("Count", 1), new XAttribute("Width", image.Width),
                    new XAttribute("Height", image.Height), new XAttribute("Bpp", 24),
                    new XElement("Layer", new XAttribute("Left", 0), new XAttribute("Top", 0), new XAttribute("Visible", 1),
                        new XAttribute("TransColor", -1), new XAttribute("Alpha", 255), new XAttribute("AlphaOn", 1),
                        new XAttribute("Name", "Layer1"), new XAttribute("Lock", 0)))));
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output, Encoding.UTF8, true);
        writer.Write("GaleX200"u8);
        WriteCompressed(writer, Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting)));
        WriteCompressed(writer, bgr);
        WriteCompressed(writer, alpha);
        return output.ToArray();
    }

    private static void WriteCompressed(BinaryWriter writer, byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, true)) zlib.Write(bytes);
        writer.Write(checked((int)output.Length));
        writer.Write(output.GetBuffer(), 0, (int)output.Length);
    }
}
