using LiveMaker.Core.Imaging;

namespace LiveMaker.Core.Formats.Gal;

/// <summary>Canvas and frame geometry/timing for consumers that do not display or validate pixels.</summary>
public sealed record GalMetadata(int Width, int Height, int BitsPerPixel, IReadOnlyList<GalFrameMetadata> Frames);
public readonly record struct GalFrameMetadata(int Width, int Height, int BitsPerPixel, int DelayMilliseconds);

public sealed class GalDocument
{
    public int Version { get; internal set; }
    public bool IsGaleX => Version >= 200;
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public int BitsPerPixel { get; internal set; }
    public int Compression { get; internal set; }
    public int CompressionLevel { get; internal set; }
    public int BlockWidth { get; internal set; }
    public int BlockHeight { get; internal set; }
    public int BackgroundColor { get; internal set; }
    public bool SynchronizePalette { get; internal set; }
    public bool NotFillBackground { get; internal set; }
    public byte[] HeaderBytes { get; internal set; } = [];
    public string? MetadataXml { get; internal set; }
    public IReadOnlyDictionary<string, string> Attributes { get; internal set; } = new Dictionary<string, string>();
    public IReadOnlyList<GalFrame> Frames { get; internal set; } = [];
}

public readonly record struct GalRectangle(int Left, int Top, int Right, int Bottom);

public sealed class GalFrame
{
    public string Name { get; internal set; } = "";
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public int BitsPerPixel { get; internal set; }
    /// <summary>Native transparent pixel value: palette index or packed BGR color, -1 for none.</summary>
    public int TransparentColor { get; internal set; } = -1;
    public int DelayMilliseconds { get; internal set; }
    public byte Disposal { get; internal set; }
    public int Reserved { get; internal set; }
    /// <summary>Palette entries in RGBA order (alpha is always 255).</summary>
    public byte[] Palette { get; internal set; } = [];
    public IReadOnlyList<GalRectangle> Rectangles0 { get; internal set; } = [];
    public IReadOnlyList<GalRectangle> Rectangles1 { get; internal set; } = [];
    public IReadOnlyDictionary<string, string> Attributes { get; internal set; } = new Dictionary<string, string>();
    public IReadOnlyList<GalLayer> Layers { get; internal set; } = [];
    public RgbaImage Composite { get; internal set; } = null!;
}

public sealed class GalLayer
{
    internal int PayloadOffset { get; set; }
    public string Name { get; internal set; } = "";
    public int Left { get; internal set; }
    public int Top { get; internal set; }
    public bool Visible { get; internal set; }
    public int TransparentColor { get; internal set; } = -1;
    public int Opacity { get; internal set; } = 255;
    public bool AlphaEnabled { get; internal set; }
    public bool Locked { get; internal set; }
    public bool IsEmpty => ColorData.Length == 0;
    public byte[] ColorData { get; internal set; } = [];
    public byte[] AlphaData { get; internal set; } = [];
    /// <summary>Decoded pixels including the enabled alpha plane and layer color key; excludes layer opacity.</summary>
    public RgbaImage Image { get; internal set; } = null!;
    public IReadOnlyDictionary<string, string> Attributes { get; internal set; } = new Dictionary<string, string>();
}

/// <summary>Playback cache: a JPEG-backed GAL has independently decodable frames.</summary>
public sealed class GalDisplayFrames
{
    private readonly RgbaImage?[] frames;
    private Func<int, RgbaImage>? decode;
    private readonly int sourceBytes;
    private int remaining;
    /// <summary>The pixels of a decoded still; checking never decodes an unrequested frame.</summary>
    public RgbaImage? DecodedStill => frames.Length == 1 ? frames[0] : null;
    public long ResidentBytes { get; private set; }
    public IEnumerable<RgbaImage> Decoded => frames.OfType<RgbaImage>();

    internal GalDisplayFrames(RgbaImage[] decoded)
    { frames = decoded; ResidentBytes = decoded.Sum(f => (long)f.Pixels.Length); }

    internal GalDisplayFrames(int count, int sourceBytes, Func<int, RgbaImage> decode)
    {
        frames = new RgbaImage?[count]; remaining = count; this.decode = decode;
        this.sourceBytes = sourceBytes; ResidentBytes = sourceBytes;
    }

    public RgbaImage GetFrame(int index)
    {
        index = Math.Clamp(index, 0, frames.Length - 1);
        if (frames[index] is { } old) return old;
        var image = decode!(index); frames[index] = image; ResidentBytes += image.Pixels.Length;
        if (--remaining == 0) { decode = null; ResidentBytes -= sourceBytes; }
        return image;
    }
}
