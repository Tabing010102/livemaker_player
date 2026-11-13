using System.Numerics;
using FontStashSharp;
using FontStashSharp.Interfaces;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Media.Text;

public sealed record NameplateOptions
{
    public string Font { get; init; } = "Microsoft YaHei";
    public float Size { get; init; } = 20;
    public int PaddingX { get; init; } = 8;
    public int PaddingY { get; init; } = 5;
    public int Outline { get; init; } = 1;
    public TextColor? Color { get; init; }
    public TextColor OutlineColor { get; init; } = TextColor.Black;
}

/// <summary>CPU-only nameplates: preserve the frame, replace its interior and center fitted, outlined Unicode ink.</summary>
public sealed class NameplateRenderer(FontProvider fonts)
{
    public RgbaImage Render(string name, RgbaImage template, NameplateOptions options)
    {
        int width = template.Width, height = template.Height;
        if (options.PaddingX < 0 || options.PaddingY < 0 || options.PaddingX * 2 >= width || options.PaddingY * 2 >= height
            || options.Size < 1 || options.Size > 512 || !float.IsFinite(options.Size) || options.Outline is < 0 or > 32)
            throw new ArgumentException("Nameplate padding, font size or outline is outside the image bounds.");
        int innerWidth = width - 2 * options.PaddingX, innerHeight = height - 2 * options.PaddingY;
        var output = new RgbaImage(width, height, template.Pixels.ToArray());
        int sample = (options.PaddingY * width + options.PaddingX) * 4;
        var background = template.Pixels.AsSpan(sample, 4).ToArray();
        var color = options.Color ?? InkColor(template, options);
        for (int y = options.PaddingY; y < height - options.PaddingY; y++)
            for (int x = options.PaddingX; x < width - options.PaddingX; x++) background.CopyTo(output.Pixels, (y * width + x) * 4);
        for (float size = options.Size; size >= 1; size--)
        {
            const int scale = 2;
            int margin = (options.Outline + 4) * scale;
            var style = new TextStyle { FontFamily = options.Font, Size = size };
            var font = fonts.GetFont(style, scale);
            var measure = font.MeasureString(name);
            var ink = new RgbaImage(Math.Max(1, (int)MathF.Ceiling(measure.X) + 2 * margin), Math.Max(1, font.LineHeight + 2 * margin),
                new byte[checked(Math.Max(1, (int)MathF.Ceiling(measure.X) + 2 * margin) * Math.Max(1, font.LineHeight + 2 * margin) * 4)]);
            var raster = new CpuRenderer(ink);
            if (options.Outline > 0) font.DrawText(raster, name, new(margin), ToColor(options.OutlineColor), effect: FontSystemEffect.Stroked, effectAmount: options.Outline * scale);
            font.DrawText(raster, name, new(margin), ToColor(color));
            var bounds = Bounds(ink);
            if (bounds.Width == 0) return output;
            int iw = (bounds.Width + scale - 1) / scale, ih = (bounds.Height + scale - 1) / scale;
            if (iw > innerWidth || ih > innerHeight) continue;
            int left = (width - iw) / 2, top = (height - ih) / 2;
            for (int y = 0; y < ih; y++)
                for (int x = 0; x < iw; x++)
                {
                    int a = 0, r = 0, g = 0, b = 0;
                    for (int sy = 0; sy < scale; sy++)
                        for (int sx = 0; sx < scale; sx++)
                        {
                            int px = bounds.X + x * scale + sx, py = bounds.Y + y * scale + sy;
                            if (px >= ink.Width || py >= ink.Height) continue;
                            int p = (py * ink.Width + px) * 4, alpha = ink.Pixels[p + 3];
                            a += alpha; r += ink.Pixels[p] * alpha; g += ink.Pixels[p + 1] * alpha; b += ink.Pixels[p + 2] * alpha;
                        }
                    if (a > 0) Blend(output, left + x, top + y, r / a, g / a, b / a, a / (scale * scale));
                }
            return output;
        }
        throw new InvalidDataException("Translated name cannot fit in the nameplate.");
    }

    private static FSColor ToColor(TextColor c) => new(c.R, c.G, c.B, c.A);
    private static TextColor InkColor(RgbaImage image, NameplateOptions options)
    {
        var colors = new Dictionary<int, int>();
        for (int y = options.PaddingY; y < image.Height - options.PaddingY; y++)
            for (int x = options.PaddingX; x < image.Width - options.PaddingX; x++)
            {
                int p = (y * image.Width + x) * 4;
                if (image.Pixels[p + 3] < 200 || image.Pixels[p] + image.Pixels[p + 1] + image.Pixels[p + 2] < 240) continue;
                int rgb = image.Pixels[p] << 16 | image.Pixels[p + 1] << 8 | image.Pixels[p + 2];
                colors[rgb] = colors.GetValueOrDefault(rgb) + 1;
            }
        int best = colors.OrderByDescending(c => c.Value).Select(c => c.Key).FirstOrDefault(0xffffff);
        return new((byte)(best >> 16), (byte)(best >> 8), (byte)best);
    }
    private static System.Drawing.Rectangle Bounds(RgbaImage image)
    {
        int left = image.Width, top = image.Height, right = -1, bottom = -1;
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                if (image.Pixels[(y * image.Width + x) * 4 + 3] > 0) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        return right < left ? default : new(left, top, right - left + 1, bottom - top + 1);
    }
    private static void Blend(RgbaImage image, int x, int y, int r, int g, int b, int a)
    {
        if (a == 0 || (uint)x >= image.Width || (uint)y >= image.Height) return;
        int p = (y * image.Width + x) * 4, da = image.Pixels[p + 3], alpha = a * 255 + da * (255 - a);
        image.Pixels[p] = (byte)((r * a * 255 + image.Pixels[p] * da * (255 - a)) / alpha);
        image.Pixels[p + 1] = (byte)((g * a * 255 + image.Pixels[p + 1] * da * (255 - a)) / alpha);
        image.Pixels[p + 2] = (byte)((b * a * 255 + image.Pixels[p + 2] * da * (255 - a)) / alpha);
        image.Pixels[p + 3] = (byte)(alpha / 255);
    }
    private sealed class CpuRenderer(RgbaImage target) : IFontStashRenderer, ITexture2DManager
    {
        public ITexture2DManager TextureManager => this;
        public object CreateTexture(int width, int height) => new RgbaImage(width, height, new byte[checked(width * height * 4)]);
        public System.Drawing.Point GetTextureSize(object texture) { var image = (RgbaImage)texture; return new(image.Width, image.Height); }
        public void SetTextureData(object texture, System.Drawing.Rectangle bounds, byte[] data)
        {
            var image = (RgbaImage)texture;
            for (int y = 0; y < bounds.Height; y++) data.AsSpan(y * bounds.Width * 4, bounds.Width * 4).CopyTo(image.Pixels.AsSpan(((y + bounds.Y) * image.Width + bounds.X) * 4));
        }
        public void Draw(object texture, Vector2 position, System.Drawing.Rectangle? source, FSColor color, float rotation, Vector2 scale, float depth)
        {
            if (rotation != 0 || scale != Vector2.One) throw new NotSupportedException("Nameplate glyphs use unrotated, unit-scale quads.");
            var image = (RgbaImage)texture; var rect = source ?? new(0, 0, image.Width, image.Height);
            for (int y = 0; y < rect.Height; y++)
                for (int x = 0; x < rect.Width; x++)
                {
                    int p = ((y + rect.Y) * image.Width + x + rect.X) * 4;
                    Blend(target, (int)MathF.Round(position.X) + x, (int)MathF.Round(position.Y) + y,
                        image.Pixels[p] * color.R / 255, image.Pixels[p + 1] * color.G / 255, image.Pixels[p + 2] * color.B / 255, image.Pixels[p + 3] * color.A / 255);
                }
        }
    }
}
