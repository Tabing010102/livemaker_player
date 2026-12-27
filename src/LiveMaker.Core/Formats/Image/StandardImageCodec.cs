using LiveMaker.Core.Imaging;
using StbImageSharp;
using System.Runtime.InteropServices;

namespace LiveMaker.Core.Formats.Image;

public static class StandardImageCodec
{
    public static RgbaImage Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Decode(data.AsMemory());
    }

    public static RgbaImage Decode(ReadOnlyMemory<byte> data)
    {
        try
        {
            using var stream = MemoryMarshal.TryGetArray(data, out var array)
                ? new MemoryStream(array.Array!, array.Offset, array.Count, writable: false) : new MemoryStream(data.ToArray(), writable: false);
            var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            return new RgbaImage(image.Width, image.Height, image.Data);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidDataException("Invalid or unsupported standard image.", exception);
        }
    }

    public static void WritePng(RgbaImage image, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(destination);
        new StbImageWriteSharp.ImageWriter().WritePng(image.Pixels, image.Width, image.Height,
            StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, destination);
    }

    public static void WriteBmp(RgbaImage image, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(destination);
        new StbImageWriteSharp.ImageWriter().WriteBmp(image.Pixels, image.Width, image.Height,
            StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, destination);
    }
}
