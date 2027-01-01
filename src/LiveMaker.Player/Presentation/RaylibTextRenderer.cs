using System.Numerics;
using FontStashSharp;
using FontStashSharp.Interfaces;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Text;
using LiveMaker.Media.Diagnostics;
using Raylib_cs;
using DrawingRectangle = System.Drawing.Rectangle;

namespace LiveMaker.Player.Presentation;

internal sealed class RaylibTextRenderer(FontProvider fonts, TextureCache images, CacheLifetime lifetime) : IFontStashRenderer, ITexture2DManager, IDisposable
{
    private sealed class Atlas(Texture2D texture) : IDisposable
    {
        public Texture2D Texture = texture;
        public void Dispose() { if (Texture.Id != 0) { Raylib.UnloadTexture(Texture); Texture = default; } }
    }
    private readonly List<Atlas> atlases = [];
    private readonly HashSet<object> live = new(ReferenceEqualityComparer.Instance);
    public HashSet<RgbaImage> PixelImages { get; } = new(ReferenceEqualityComparer.Instance);
    internal HashSet<RgbaImage>? TargetPixelImages { get; set; }
    internal void TouchUsed(HashSet<RgbaImage> pixelImages)
    {
        lastGlyphUse = lifetime.Now;
        if (pixelImages.Count != 0) PixelImages.UnionWith(pixelImages);
    }
    private long draws, uploads, evictions, activeWorkingSet, lastGlyphUse, atlasRevision, bytes;
    private bool resetPending, rebuilding, pagesChanged;
    public long BudgetBytes
    {
        get;
        set { if (field != value) resetPending = Statistics.Bytes > Math.Max(value, activeWorkingSet); field = value; }
    } = 16L * 1024 * 1024;
    public CacheStatistics Statistics => new(atlases.Count(a => a.Texture.Id != 0), atlases.Sum(a => (long)a.Texture.Width * a.Texture.Height * 4), draws, uploads, evictions, BudgetBytes, activeWorkingSet);
    public bool BeginFrame()
    {
        PixelImages.Clear();
        fonts.BeginFrame();
        rebuilding = resetPending;
        if (resetPending) ResetPages();
        return rebuilding || atlasRevision != fonts.AtlasRevision;
    }
    public bool TrimIdle()
    {
        if (atlases.Count == 0 || !lifetime.Expired(lifetime.Now, lastGlyphUse)) return false;
        activeWorkingSet = 0;
        ResetPages();
        return true;
    }
    private void ResetPages()
    {
        evictions += Statistics.Entries;
        fonts.ResetAtlases();
        // PlatformAgnostic FontSystem.Reset drops atlas references but leaves GPU ownership to the adapter.
        foreach (var atlas in atlases) atlas.Dispose();
        atlases.Clear(); live.Clear(); bytes = 0;
        resetPending = false;
    }
    public void EndFrame()
    {
        fonts.TrimUnused();
        if (pagesChanged || atlasRevision != fonts.AtlasRevision)
        {
            // A page can leave FontStash only when pages/systems change. No full atlas scan,
            // LINQ enumerators or per-frame resident-set allocation on a steady scene.
            atlasRevision = fonts.AtlasRevision; pagesChanged = false; bytes = 0;
            live.Clear(); live.UnionWith(fonts.AtlasTextures);
            foreach (var atlas in atlases)
                if (atlas.Texture.Id != 0 && !live.Contains(atlas)) { atlas.Dispose(); evictions++; }
                else bytes += (long)atlas.Texture.Width * atlas.Texture.Height * 4;
            atlases.RemoveAll(a => a.Texture.Id == 0);
            live.Clear();
        }
        if (rebuilding) activeWorkingSet = bytes;
        resetPending = bytes > Math.Max(BudgetBytes, activeWorkingSet);
    }
    public ITexture2DManager TextureManager => this;
    public object CreateTexture(int width, int height)
    {
        lastGlyphUse = lifetime.Now;
        var atlas = new Atlas(TextureCache.Upload(new(width, height, new byte[checked(width * height * 4)])));
        atlases.Add(atlas); pagesChanged = true; return atlas;
    }
    public System.Drawing.Point GetTextureSize(object texture) { var t = ((Atlas)texture).Texture; return new(t.Width, t.Height); }
    public unsafe void SetTextureData(object texture, DrawingRectangle bounds, byte[] data)
    {
        uploads++;
        Rlgl.DrawRenderBatchActive();
        fixed (byte* pixels = data) Raylib.UpdateTextureRec(((Atlas)texture).Texture, new(bounds.X, bounds.Y, bounds.Width, bounds.Height), pixels);
    }
    public void Draw(object texture, Vector2 position, DrawingRectangle? source, FSColor color, float rotation, Vector2 scale, float depth)
    {
        draws++; lastGlyphUse = lifetime.Now;
        var t = ((Atlas)texture).Texture;
        var r = source ?? new DrawingRectangle(0, 0, t.Width, t.Height);
        Raylib.DrawTexturePro(t, new(r.X, r.Y, r.Width, r.Height), new(position.X, position.Y, r.Width * scale.X, r.Height * scale.Y), Vector2.Zero, rotation, new(color.R, color.G, color.B, color.A));
    }

    public void Draw(TextItem item, Viewport viewport)
    {
        if (Math.Abs(item.Layout.OutputScale - viewport.Scale) > .001f)
            throw new InvalidOperationException("Re-layout text at the current output scale before rendering.");
        foreach (var e in item.Layout.Elements)
        {
            float opacity = item.Opacities is { } opacities && e.RevealIndex < opacities.Count ? opacities[e.RevealIndex] : TextLayoutResult.RevealOpacity(e.RevealIndex, item.RevealProgress);
            if (opacity <= 0) continue;
            Vector2 position = viewport.ToOutput(item.Position + e.Position);
            if (e.Fragment is InlineImage inline)
            {
                RgbaImage image = inline.Image;
                if (inline.Link is not null && inline.Link == item.PressedLink) image = inline.DownImage ?? image;
                else if (inline.Link is not null && inline.Link == item.HoverLink) image = inline.HoverImage ?? image;
                Raylib.DrawTexturePro(images.Get(image), new(0, 0, image.Width, image.Height), new(position.X, position.Y, e.Size.X * viewport.Scale, e.Size.Y * viewport.Scale), Vector2.Zero, 0, new Color(255, 255, 255, (int)(255 * opacity)));
                continue;
            }
            var style = e.Style!;
            if (e.Fragment.Link is { Length: > 0 } link)
            {
                var overrideColor = link == item.HoverLink ? item.HoverLinkColor ?? item.LinkColor : item.LinkColor;
                if (overrideColor is { } linkColor) style = style with { Color = linkColor };
            }
            if (fonts.TryPixelGlyphs(e.Text, style, out var pixel, out var glyphs))
            {
                if (style.UserScale != 1) style = style with { OutlineWidth = style.OutlineWidth / style.UserScale, ShadowOffset = style.ShadowOffset / style.UserScale };
                if (style.FixedPitch.HasValue) position += new Vector2(style.OutlineWidth * viewport.Scale);
                foreach (var glyph in glyphs)
                {
                    if (glyph.Image is { } image)
                    {
                        PixelImages.Add(image);
                        TargetPixelImages?.Add(image);
                        var glyphPosition = position + new Vector2(glyph.BearingX, pixel.Ascent - glyph.BearingY) * viewport.Scale;
                        void DrawPixel(Vector2 offset, TextColor tint) => Raylib.DrawTexturePro(images.Get(image), new(0, 0, image.Width, image.Height),
                            new(glyphPosition.X + offset.X, glyphPosition.Y + offset.Y, image.Width * viewport.Scale, image.Height * viewport.Scale), Vector2.Zero, 0,
                            new(tint.R, tint.G, tint.B, (byte)(tint.A * opacity)));
                        if (style.ShadowOffset != Vector2.Zero) DrawPixel(style.ShadowOffset * viewport.Scale, style.ShadowColor);
                        int outline = Math.Clamp((int)MathF.Ceiling(style.OutlineWidth * viewport.Scale), 0, 32);
                        for (int y = -outline; y <= outline; y++)
                            for (int x = -outline; x <= outline; x++)
                                if ((x != 0 || y != 0) && x * x + y * y <= outline * outline) DrawPixel(new(x, y), style.OutlineColor);
                        DrawPixel(Vector2.Zero, style.Color);
                    }
                    position.X += glyph.Advance * viewport.Scale;
                }
                position = viewport.ToOutput(item.Position + e.Position);
            }
            else
            {
                var font = fonts.DrawingFont(e.Text, style, viewport.Scale, out var offset);
                var origin = position + offset;
                if (style.ShadowOffset != Vector2.Zero)
                    font.DrawText(this, e.Text, origin + style.ShadowOffset * viewport.Scale, Tint(style.ShadowColor, opacity));
                if (style.OutlineWidth > 0)
                    font.DrawText(this, e.Text, origin, Tint(style.OutlineColor, opacity), effect: FontSystemEffect.Stroked, effectAmount: Math.Max(1, (int)MathF.Round(style.OutlineWidth * viewport.Scale)));
                font.DrawText(this, e.Text, origin, Tint(style.Color, opacity));
            }
            var color = new Color(style.Color.R, style.Color.G, style.Color.B, (byte)(style.Color.A * opacity));
            if (style.Underline) Raylib.DrawRectangleRec(new(position.X, position.Y + e.Size.Y * viewport.Scale * .9f, e.Size.X * viewport.Scale, Math.Max(1, viewport.Scale)), color);
            if (style.Strikeout) Raylib.DrawRectangleRec(new(position.X, position.Y + e.Size.Y * viewport.Scale * .5f, e.Size.X * viewport.Scale, Math.Max(1, viewport.Scale)), color);
        }
    }
    private static FSColor Tint(TextColor color, float opacity) => new(color.R, color.G, color.B, (byte)(color.A * opacity));
    public void Dispose() { foreach (var atlas in atlases) atlas.Dispose(); atlases.Clear(); }
}
