using LiveMaker.Core.Imaging;
using StbImageSharp;

namespace LiveMaker.Core.Formats.Image;

public static class StandardImageCodec
{
    public static RgbaImage Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            var image = ImageResult.FromMemory(data, ColorComponents.RedGreenBlueAlpha);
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
}
