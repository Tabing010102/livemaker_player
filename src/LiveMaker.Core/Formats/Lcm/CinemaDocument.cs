namespace LiveMaker.Core.Formats.Lcm;

public readonly record struct CinemaPoint(int X, int Y);
public readonly record struct CinemaRange<T>(T Start, T End);

/// <summary>A complete serialized field with its original offset, for not-yet-named effect parameters.</summary>
public sealed record CinemaField(string Name, int Offset, byte[] Bytes);

public enum CinemaTrackKind : byte { Image, Text, Box, Wipe, Sound, Tile, Particle, Fire }

public sealed record CinemaTransform(
    CinemaPoint Pivot,
    CinemaRange<CinemaPoint> Position,
    byte PositionCurveX, byte PositionCurveY,
    CinemaRange<double> Rotation,
    CinemaRange<double> ScaleX, byte ScaleCurveX,
    CinemaRange<int> Opacity, byte OpacityCurve,
    CinemaRange<CinemaPoint> ClipOrigin, CinemaRange<CinemaPoint> ClipSize,
    byte ClipCurveX, byte ClipCurveY,
    CinemaRange<double> ScaleY, byte ScaleCurveY,
    CinemaRange<CinemaPoint> ExtraPosition)
{
    // The original parser named this byte OpacityCurve. Native VMT +0x2C uses it for rotation.
    public byte RotationCurve => OpacityCurve;
    public CinemaRange<int> BlurSpan => new(ExtraPosition.Start.X, ExtraPosition.End.X);
    public CinemaRange<int> BlurDelay => new(ExtraPosition.Start.Y, ExtraPosition.End.Y);
}

public abstract record CinemaContent;
public sealed record CinemaImage(string Source, CinemaTransform Transform, IReadOnlyList<CinemaField> TileFields) : CinemaContent;
public sealed record CinemaText(string Text, byte TextMode, string FontName, int FontSize, int FontParameter,
    byte FontStyle, int Color, byte Antialias, CinemaTransform Transform) : CinemaContent;
public sealed record CinemaSound(string Source, CinemaRange<int> Volume, CinemaRange<int> Pan,
    byte VolumeCurve, byte PanCurve) : CinemaContent;
public sealed record CinemaWipe(byte Type, string Source, int Parameter0, int Parameter1, byte Flag0, byte Flag1) : CinemaContent;
/// <summary>All effect fields are retained in disk order, with native object offsets in their names.</summary>
public sealed record CinemaEffect(CinemaTrackKind Kind, string? Source, IReadOnlyList<CinemaField> Fields) : CinemaContent;

public sealed class CinemaTrack
{
    public string Name { get; internal set; } = "";
    internal CinemaTrack Clone() => (CinemaTrack)MemberwiseClone();
    public byte TypeByte { get; internal set; }
    public CinemaTrackKind Kind => (CinemaTrackKind)(TypeByte & 0x7F);
    public bool HighTypeFlag => (TypeByte & 0x80) != 0;
    public int Previous { get; internal set; }
    public int Duration { get; internal set; }
    public int Order { get; internal set; }
    public int AuthoredStart { get; internal set; }
    public int Period { get; internal set; }
    public int Parameter { get; internal set; }
    public byte Flag0 { get; internal set; }
    public byte Flag1 { get; internal set; }
    public byte Flag2 { get; internal set; }
    public bool FlipX => Flag0 != 0;
    public bool FlipY => Flag1 != 0;
    public bool OppositeSurface => Flag2 != 0;
    public int Priority => Parameter;
    public int Offset { get; internal set; }
    public int ByteLength { get; internal set; }
    public CinemaContent Content { get; internal set; } = null!;
}

public sealed class CinemaDocument
{
    public string Signature { get; internal set; } = "";
    public int Version { get; internal set; }
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public int BackgroundColor { get; internal set; }
    public byte AnchorEnabled { get; internal set; }
    public CinemaPoint Anchor { get; internal set; }
    public int Parameter { get; internal set; }
    public IReadOnlyList<CinemaTrack> Tracks { get; internal set; } = [];
    public ReadOnlyMemory<byte> OriginalBytes { get; internal set; }

    /// <summary>Native versions through 106 use 30 Hz units, later versions use 60 Hz units.</summary>
    public int TimeUnitMultiplier => Version <= 106 ? 2 : 1;
    public long RepeatStartFrame => (long)Parameter * TimeUnitMultiplier;

    public long GetStartFrame(int index)
    {
        if ((uint)index >= Tracks.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var seen = new HashSet<int>();
        long result = 0;
        while (true)
        {
            if (!seen.Add(index)) throw new InvalidDataException("Cyclic cinema predecessor chain.");
            var track = Tracks[index];
            if (track.Previous == -1) return checked((result + track.AuthoredStart) * TimeUnitMultiplier);
            index = track.Previous;
            if ((uint)index >= Tracks.Count) throw new InvalidDataException("Invalid cinema predecessor.");
            result = checked(result + Tracks[index].Duration);
        }
    }

    public long DurationFrames => Tracks.Count == 0 ? 0 : Enumerable.Range(0, Tracks.Count)
        .Max(i => GetStartFrame(i) + (long)Tracks[i].Duration * TimeUnitMultiplier);
}
