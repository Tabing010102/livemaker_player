namespace LiveMaker.Core.Imaging;

/// <summary>Top-down, tightly packed, straight-alpha RGBA8 pixels.</summary>
public sealed class RgbaImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public RgbaImage(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0 || (long)width * height > 268_435_456)
            throw new ArgumentOutOfRangeException(nameof(width), "Invalid image dimensions.");
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.Length != checked(width * height * 4))
            throw new ArgumentException("The buffer must contain exactly width * height * 4 bytes.", nameof(pixels));
        Width = width;
        Height = height;
        Pixels = pixels;
    }
}
