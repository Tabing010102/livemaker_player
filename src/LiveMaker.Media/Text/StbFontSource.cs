using FontStashSharp.Interfaces;
using FontStashSharp.Rasterizers.StbTrueTypeSharp;
using static StbTrueTypeSharp.StbTrueType;

namespace LiveMaker.Media.Text;

/// <summary>FontStashSharp's stb scaling, rounding and rasterization, with borrowed font data.
/// Unlike CreateFont(byte[], offset), stbtt_InitFont takes the collection base without copying.</summary>
internal sealed unsafe class StbFontSource : IFontSource
{
    private readonly FontLease lease;
    private readonly StbTrueTypeSharpSettings settings;
    private readonly int ascent, descent, lineHeight;
    private stbtt_fontinfo? info;
    private stbtt_fontinfo Font => info ?? throw new ObjectDisposedException(nameof(StbFontSource));

    internal StbFontSource(FontStorage storage, SystemFontFace face, StbTrueTypeSharpSettings settings)
    {
        this.settings = settings;
        lease = storage.Open(face);
        try
        {
            info = new() { useOldRasterizer = settings.UseOldRasterizer }; // isDataCopy=false: stb must not free the view.
            if (stbtt_InitFont(info, lease.View.Pointer, lease.Face.Offset) == 0) throw new InvalidDataException("Unsupported sfnt face.");
            int a, d, gap; stbtt_GetFontVMetrics(info, &a, &d, &gap);
            (ascent, descent, lineHeight) = (a, d, a - d + gap);
        }
        catch { info?.Dispose(); lease.Dispose(); throw; }
    }

    public float CalculateScaleForTextShaper(float size)
    {
        float scale = settings.UseEmToPixelsScale ? stbtt_ScaleForMappingEmToPixels(Font, size) : stbtt_ScaleForPixelHeight(Font, size);
        GC.KeepAlive(lease); return scale;
    }

    public void GetMetricsForSize(float size, out int a, out int d, out int line)
    {
        float scale = CalculateScaleForTextShaper(size);
        (a, d, line) = ((int)(ascent * scale + .5f), (int)(descent * scale - .5f), (int)(lineHeight * scale + .5f));
    }

    public int? GetGlyphId(int codepoint)
    {
        var font = Font;
        int id = stbtt_FindGlyphIndex(font, codepoint);
        GC.KeepAlive(lease); return id > 0 && id < font.numGlyphs ? id : null;
    }

    public void GetGlyphMetrics(int id, float size, out int advance, out int x0, out int y0, out int x1, out int y1)
    {
        float scale = CalculateScaleForTextShaper(size);
        int width, left, top, right, bottom;
        stbtt_GetGlyphHMetrics(Font, id, &width, null);
        stbtt_GetGlyphBitmapBox(Font, id, scale, scale, &left, &top, &right, &bottom);
        (advance, x0, y0, x1, y1) = ((int)(width * scale + .5f), left, top, right + settings.KernelWidth, bottom + settings.KernelHeight);
        GC.KeepAlive(lease);
    }

    public void RasterizeGlyphBitmap(int id, float size, byte[] buffer, int start, int width, int height, int stride)
    {
        float scale = CalculateScaleForTextShaper(size);
        if (height == 0 || width == 0) return;
        if (width < 0 || height < 0 || stride < width) throw new ArgumentOutOfRangeException(nameof(stride));
        fixed (byte* p = buffer.AsSpan(start, checked((height - 1) * stride + width)))
        {
            stbtt_MakeGlyphBitmap(Font, p, width, height, stride, scale, scale, id);
            if (settings.KernelWidth > 0) stbtt__v_prefilter(p, width, height, stride, (uint)settings.KernelWidth);
            if (settings.KernelHeight > 0) stbtt__h_prefilter(p, width, height, stride, (uint)settings.KernelHeight);
        }
        GC.KeepAlive(lease);
    }

    public void RasterizeGlyphSDF(int id, float size, byte[] buffer, int start, int padding, byte onEdge, float distanceScale)
    {
        int w, h, x, y;
        byte* sdf = stbtt_GetGlyphSDF(Font, CalculateScaleForTextShaper(size), id, padding, onEdge, distanceScale, &w, &h, &x, &y);
        GC.KeepAlive(lease);
        if (sdf == null) return;
        try { new ReadOnlySpan<byte>(sdf, checked(w * h)).CopyTo(buffer.AsSpan(start)); }
        finally { stbtt_FreeSDF(sdf, null); }
    }

    public int GetGlyphKernAdvance(int left, int right, float size)
    {
        int units = stbtt_GetGlyphKernAdvance(Font, left, right);
        return (int)(units * CalculateScaleForTextShaper(size));
    }

    public void Dispose()
    {
        info?.Dispose(); info = null; lease.Dispose();
    }
}
