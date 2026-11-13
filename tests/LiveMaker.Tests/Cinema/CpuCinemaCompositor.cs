using LiveMaker.Core.Cinema;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Tests.Cinema;

/// <summary>Small nearest-neighbor reference compositor for timeline evidence, not a production renderer.</summary>
internal static class CpuCinemaCompositor
{
    internal static RgbaImage Render(int width, int height, IEnumerable<CinemaElement> elements,
        Func<CinemaImageState, RgbaImage?> imageSource, byte background = 0)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = pixels[i + 1] = pixels[i + 2] = background; pixels[i + 3] = 255;
        }
        foreach (var element in elements)
        {
            var pose = element.Pose;
            RgbaImage? image = element.Content is CinemaImageState source ? imageSource(source) : null;
            var box = element.Content as CinemaBoxState;
            int w = image?.Width ?? box?.Width ?? 0, h = image?.Height ?? box?.Height ?? 0;
            if (w <= 0 || h <= 0 || pose.ScaleX == 0 || pose.ScaleY == 0) continue;
            double angle = pose.RotationDegrees * Math.PI / 180;
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (pose.Clip is { } clip && (x < clip.X || y < clip.Y || x >= clip.X + clip.Width || y >= clip.Y + clip.Height)) continue;
                    double dx = x + 0.5 - pose.Position.X, dy = y + 0.5 - pose.Position.Y;
                    int ix = (int)Math.Floor((dx * cos + dy * sin) / pose.ScaleX + pose.Pivot.X);
                    int iy = (int)Math.Floor((-dx * sin + dy * cos) / pose.ScaleY + pose.Pivot.Y);
                    if (pose.FlipX) ix = w - 1 - ix;
                    if (pose.FlipY) iy = h - 1 - iy;
                    if ((uint)ix >= w || (uint)iy >= h) continue;
                    int offset = (y * width + x) * 4;
                    int sourceOffset = (iy * w + ix) * 4;
                    double alpha = image is null ? 1 : image.Pixels[sourceOffset + 3] / 255.0;
                    double strength = pose.Blend.Strength / 255.0 * alpha;
                    int color = box is not null && (ix < box.BorderWidth || iy < box.BorderWidth
                        || ix >= w - box.BorderWidth || iy >= h - box.BorderWidth) ? box.BorderColor : box?.Color ?? 0;
                    for (int c = 0; c < 3; c++)
                    {
                        int value = image is null ? (color >> (8 * c)) & 255 : image.Pixels[sourceOffset + c];
                        double blended = pose.Blend.Mode == CinemaBlendMode.Additive
                            ? pixels[offset + c] + value * strength
                            : pixels[offset + c] * (1 - strength) + value * strength;
                        pixels[offset + c] = (byte)Math.Clamp(Math.Round(blended, MidpointRounding.ToEven), 0, 255);
                    }
                }
            }
        }
        return new(width, height, pixels);
    }
}
