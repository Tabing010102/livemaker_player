using LiveMaker.Core.Imaging;
using LiveMaker.Media.Diagnostics;
using Raylib_cs;
using System.Diagnostics;

namespace LiveMaker.Player.Presentation;

/// <summary>GL-thread owned. Trim only after submitted batches, with every retained scene image pinned.</summary>
public sealed class TextureCache : IDisposable
{
    public const long DefaultBudgetBytes = 128L * 1024 * 1024;
    private readonly BudgetCache<RgbaImage, Texture2D> textures;
    private readonly Dictionary<RgbaImage, long> revisions = new(ReferenceEqualityComparer.Instance);
    public TextureCache(long budgetBytes = DefaultBudgetBytes, CacheLifetime? lifetime = null)
    {
        textures = new(budgetBytes, ReferenceEqualityComparer.Instance, lifetime) { Removed = (image, texture) => { revisions.Remove(image); Raylib.UnloadTexture(texture); } };
    }
    public CacheStatistics Statistics => textures.Statistics;
    internal int Count => textures.Count;
    internal bool NeedsTrim(bool recheckPins) => textures.NeedsTrim(recheckPins);
    public Action<MediaOperation>? Operation { get; set; }
    public long BudgetBytes { get => textures.BudgetBytes; set => textures.BudgetBytes = value; }
    public Texture2D Get(RgbaImage image)
    {
        if (!textures.TryGet(image, out var texture))
        {
            long started = Stopwatch.GetTimestamp();
            texture = Upload(image); textures.Set(image, texture, image.Pixels.LongLength);
            Operation?.Invoke(new("texture-upload", $"{image.Width}x{image.Height}", Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        }
        return texture;
    }
    public unsafe Texture2D Get(RgbaImage image, long revision)
    {
        bool existed = textures.TryGet(image, out var texture);
        if (!existed) texture = Get(image);
        else if (!revisions.TryGetValue(image, out long previous) || previous != revision)
        {
            Rlgl.DrawRenderBatchActive();
            fixed (byte* pixels = image.Pixels) Raylib.UpdateTexture(texture, pixels);
        }
        revisions[image] = revision; return texture;
    }
    public void Trim(IReadOnlySet<RgbaImage> retained) => textures.Trim((image, _) => retained.Contains(image));
    public void Invalidate(RgbaImage image) => textures.Remove(image);
    public void Dispose() => textures.Clear();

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
