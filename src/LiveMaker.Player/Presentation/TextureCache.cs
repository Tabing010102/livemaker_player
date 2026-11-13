using LiveMaker.Core.Imaging;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

/// <summary>GL-thread owned. Images are immutable by contract until explicitly invalidated.</summary>
public sealed class TextureCache : IDisposable
{
    private readonly Dictionary<RgbaImage, Texture2D> textures = new(ReferenceEqualityComparer.Instance);
    public Texture2D Get(RgbaImage image)
    {
        if (!textures.TryGetValue(image, out var texture))
        {
            texture = Upload(image);
            textures.Add(image, texture);
        }
        return texture;
    }
    public void Invalidate(RgbaImage image) { if (textures.Remove(image, out var texture)) Raylib.UnloadTexture(texture); }
    public void Dispose() { foreach (var texture in textures.Values) Raylib.UnloadTexture(texture); textures.Clear(); }

    internal static unsafe Texture2D Upload(RgbaImage image)
    {
        fixed (byte* pixels = image.Pixels)
        {
            var raw = new Image { Data = pixels, Width = image.Width, Height = image.Height, Mipmaps = 1, Format = PixelFormat.UncompressedR8G8B8A8 };
            var texture = Raylib.LoadTextureFromImage(raw);
            if (!Raylib.IsTextureValid(texture)) throw new InvalidOperationException("Could not upload texture.");
            Raylib.SetTextureFilter(texture, TextureFilter.Bilinear);
            return texture;
        }
    }
}
