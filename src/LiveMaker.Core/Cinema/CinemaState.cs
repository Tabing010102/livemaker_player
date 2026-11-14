using LiveMaker.Core.Formats.Lcm;

namespace LiveMaker.Core.Cinema;

public enum CinemaBlendMode { Alpha, Additive }

/// <summary>Strength is deliberately not a byte: native alpha 600 means additive strength 344.</summary>
public readonly record struct CinemaBlend(long NativeAlpha, CinemaBlendMode Mode, long Strength)
{
    public static CinemaBlend FromInterpolatedOpacity(int value)
    {
        long native = value < 0 ? 256L - value : value;
        return native > 255 ? new(native, CinemaBlendMode.Additive, native - 256) : new(native, CinemaBlendMode.Alpha, native);
    }
}

public readonly record struct CinemaRectangle(int X, int Y, int Width, int Height);

public sealed record CinemaPose(CinemaPoint Position, CinemaPoint Pivot, double ScaleX, double ScaleY,
    double RotationDegrees, bool FlipX, bool FlipY, CinemaBlend Blend, CinemaRectangle? Clip,
    CinemaPoint ExtensionValues)
{
    public int BlurSpan => ExtensionValues.X;
    public int BlurDelay => ExtensionValues.Y;
    // This runtime's image default is 255 (unmodified); frame lists serialize no brightness envelope.
    public int NativeBrightness => 255;
}

/// <summary>Resource metadata only; no pixels, filesystem, or device dependencies.</summary>
public sealed record CinemaImageFrameInfo(int Width, int Height, int DelayMilliseconds, CinemaPoint Origin = default);
public sealed record CinemaImageInfo(IReadOnlyList<CinemaImageFrameInfo> Frames);

public abstract record CinemaElementContent;
public sealed record CinemaImageState(string Source, int FrameIndex, bool MetadataResolved,
    int Width, int Height, CinemaTileState? Tile = null) : CinemaElementContent;
public sealed record CinemaTextState(CinemaText Style) : CinemaElementContent;
public sealed record CinemaBoxState(int Width, int Height, int Color, int BorderWidth, int BorderColor) : CinemaElementContent;
public sealed record CinemaTileState(int Width, int Height, CinemaPoint Scroll, CinemaPoint Spacing);
public sealed record CinemaProceduralState(CinemaEffect Parameters, long LocalFrame, CinemaPoint Size,
    string UnimplementedReason = "") : CinemaElementContent
{
    public Vm.ParticleParameters? Particle { get; init; }
    public string Source => Parameters.Source ?? "";
    public int Delay { get; init; }
    public int DelayRange { get; init; }
    public CinemaPoint Appear { get; init; }
    public CinemaPoint AppearRange { get; init; }
    public int Power { get; init; }
    public int LeadTimeMs { get; init; }
    public bool RepeatedImage { get; init; }
}

/// <summary>Elements are ordered back-to-front; TrackIndex retains the original file order.</summary>
public sealed record CinemaElement(int TrackIndex, int RootTrackIndex, int Priority, int Surface,
    long LocalFrame, CinemaPose Pose, CinemaElementContent Content)
{
    public IReadOnlyList<CinemaElement> Trail { get; init; } = [];
}
public sealed record CinemaWipeState(int TrackIndex, CinemaWipe Parameters, long LocalFrame, long DurationFrames,
    int FromSurface, int ToSurface)
{
    /// <summary>Endpoint-normalized progress; effect-specific raster timing belongs to the renderer.</summary>
    public double Progress => DurationFrames <= 1 ? 1 : (double)LocalFrame / (DurationFrames - 1);
}
public sealed record CinemaSoundState(int TrackIndex, int RootTrackIndex, string Source, long PositionFrames,
    int Volume, int Pan);
public enum CinemaSoundEventKind { Stop, Start }
public sealed record CinemaSoundEvent(long AtFrame, CinemaSoundEventKind Kind, CinemaSoundState Sound);
public sealed record CinemaSnapshot(long ElapsedFrame, long Frame, bool IsComplete, long Cycle,
    IReadOnlyList<CinemaElement> Elements, IReadOnlyList<CinemaSoundState> Sounds,
    IReadOnlyList<CinemaWipeState> Wipes)
{
    public int PrimarySurface { get; init; }
}
