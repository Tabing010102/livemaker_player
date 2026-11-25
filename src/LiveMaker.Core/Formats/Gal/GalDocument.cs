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
