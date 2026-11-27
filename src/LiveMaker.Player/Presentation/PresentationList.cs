using System.Numerics;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Text;

namespace LiveMaker.Player.Presentation;

public readonly record struct RectF(float X, float Y, float Width, float Height);
public abstract record PresentationItem
{
    public RectF? Clip { get; init; }
    public long Alpha { get; init; } = 255;
    public Matrix3x2 Transform { get; init; } = Matrix3x2.Identity;
    public float Brightness { get; init; } = 1;
}
public sealed record SolidItem(RectF Destination, TextColor Color) : PresentationItem;
/// <summary>Whole-image quads in row-major order; End is the exclusive limit on tile origins.</summary>
public sealed record TileRunItem(RgbaImage Image, RectF First, Vector2 Step, Vector2 End) : PresentationItem;
public sealed record SpriteItem(RgbaImage Image, RectF Destination, RectF? Source = null) : PresentationItem
{
    public float Rotation { get; init; }
    public Vector2 RotationOrigin { get; init; }
    public long? TextureRevision { get; init; }
}
public readonly record struct ParticleSprite(RgbaImage Image, RectF Destination, float Rotation);
public sealed record ParticleBatchItem(IReadOnlyList<ParticleSprite> Sprites) : PresentationItem;
public sealed record WaveItem(PresentationList Children, RectF Bounds, float Amplitude, float Wavelength, float Phase) : PresentationItem;
public sealed record TextItem(TextLayoutResult Layout, Vector2 Position, float RevealProgress = float.MaxValue) : PresentationItem
{
    internal bool FromMessage { get; init; }
    public IReadOnlyList<float>? Opacities { get; init; }
    public string? HoverLink { get; init; }
    public string? PressedLink { get; init; }
    public TextColor? LinkColor { get; init; }
    public TextColor? HoverLinkColor { get; init; }
}
public sealed record CinemaTransitionItem(PresentationList From, PresentationList To, RectF Bounds,
    int NativeType, float Progress, string Source, int Parameter0, int Parameter1, bool Reverse) : PresentationItem
{
    public RgbaImage? Mask { get; init; }
    public float DurationMs { get; init; }
}
/// <summary>Back-to-front order is supplied by the host; no VM or scene-tree dependency.</summary>
public sealed record PresentationList(IReadOnlyList<PresentationItem> Items)
{
    public TextColor Background { get; init; } = TextColor.Black;
}
public enum FlipEffect
{
    None, Fade, BlindH, BlindV, CurtainH, CurtainV, ScrollH, ScrollV, Grid, GridH, GridV, Dither,
    White, Black, Flash, Mosaic, SudareH, SudareV, Spot, MaskFade, MaskWhite, MaskBlack, Small, Big,
    Ripple, BlurWhite, BlurBlack, TwistH, TwistV, Crack, ZoomIn, ClockHand, RubberH, RubberV, Fan,
    WFan, Circle, BlockCoil, BlockRandom
}
public sealed record TransitionSettings(FlipEffect Effect, bool Reverse = false, int Parameter0 = 0, int Parameter1 = 0,
    bool DifferenceOnly = false, RgbaImage? Mask = null);

public readonly record struct Viewport(float Scale, float X, float Y, float Width, float Height)
{
    public static Viewport Fit(int logicalWidth, int logicalHeight, int outputWidth, int outputHeight)
    {
        if (logicalWidth <= 0 || logicalHeight <= 0 || outputWidth <= 0 || outputHeight <= 0) throw new ArgumentOutOfRangeException(nameof(logicalWidth));
        float scale = Math.Min((float)outputWidth / logicalWidth, (float)outputHeight / logicalHeight);
        float width = logicalWidth * scale, height = logicalHeight * scale;
        return new(scale, (outputWidth - width) / 2, (outputHeight - height) / 2, width, height);
    }
    public Vector2 ToLogical(Vector2 output) => (output - new Vector2(X, Y)) / Scale;
    public Vector2 ToOutput(Vector2 logical) => logical * Scale + new Vector2(X, Y);
    public bool Contains(Vector2 output) => output.X >= X && output.Y >= Y && output.X < X + Width && output.Y < Y + Height;
}
