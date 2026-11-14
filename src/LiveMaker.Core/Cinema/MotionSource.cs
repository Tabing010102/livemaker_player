using LiveMaker.Core.Formats.Lcm;

namespace LiveMaker.Core.Cinema;

[Flags]
public enum MotionOwnedProperties
{
    None = 0, Center = 1, Scale = 2, Rotation = 4, Flip = 8, ZoomedCoordinates = 16,
    Opacity = 32, Clip = 64, ImageFrame = 128, Size = 256, TextAndFont = 512,
    ColorAndBorder = 1024, Brightness = 2048, TileScrollAndSpacing = 4096,
    Transform = Center | Scale | Rotation | Flip | ZoomedCoordinates,
}
public enum MotionHostKind { Image, Button, Box, Text, Tile }
public sealed record MotionSourceState(CinemaElement? Element, bool IsComplete, MotionOwnedProperties OwnedProperties);

/// <summary>Adapts the shared timeline to native motion's single-component property replacement.</summary>
public sealed class MotionSource(CinemaTimeline timeline)
{
    public CinemaTimeline Timeline { get; } = timeline ?? throw new ArgumentNullException(nameof(timeline));

    public static MotionOwnedProperties GetOwnedProperties(MotionHostKind kind) => kind switch
    {
        MotionHostKind.Box => MotionOwnedProperties.Size | MotionOwnedProperties.ColorAndBorder
            | MotionOwnedProperties.Opacity | MotionOwnedProperties.Clip | MotionOwnedProperties.Center,
        MotionHostKind.Text => MotionOwnedProperties.TextAndFont | MotionOwnedProperties.ColorAndBorder
            | MotionOwnedProperties.Opacity | MotionOwnedProperties.Clip | MotionOwnedProperties.Center
            | MotionOwnedProperties.Scale | MotionOwnedProperties.Rotation | MotionOwnedProperties.ZoomedCoordinates,
        MotionHostKind.Tile => MotionOwnedProperties.Size | MotionOwnedProperties.TileScrollAndSpacing
            | MotionOwnedProperties.Opacity | MotionOwnedProperties.Clip | MotionOwnedProperties.Scale
            | MotionOwnedProperties.Flip | MotionOwnedProperties.Brightness,
        _ => MotionOwnedProperties.Transform | MotionOwnedProperties.Opacity | MotionOwnedProperties.Clip
            | MotionOwnedProperties.Brightness | (kind == MotionHostKind.Image ? MotionOwnedProperties.ImageFrame : 0),
    };

    /// <param name="anchorPosition">The host's captured local XY, refreshed when the VM explicitly moves the host.</param>
    /// <param name="parentOrigin">Parent translation, applied once after evaluating motion coordinates.</param>
    public MotionSourceState EvaluateFrame(long elapsedFrame, CinemaPoint anchorPosition = default,
        CinemaPoint parentOrigin = default, bool repeat = false, MotionHostKind kind = MotionHostKind.Image, int hostPriority = 0)
    {
        var (frame, cycle) = Timeline.ResolveFrame(elapsedFrame, repeat);
        var element = Timeline.LastMotionElement(frame, cycle > 0 ? Timeline.RepeatStartFrame : 0);
        if (element is null && cycle > 0) element = Timeline.LastMotionElement(Timeline.DurationFrames - 1);
        if (element is not null)
        {
            var document = Timeline.Document;
            var p = element.Pose.Position;
            int x = parentOrigin.X, y = parentOrigin.Y;
            if (document.AnchorEnabled != 0) { x += anchorPosition.X - document.Anchor.X; y += anchorPosition.Y - document.Anchor.Y; }
            var trail = element.Pose.BlurSpan > 0 ? Timeline.EvaluateTrail(element.TrackIndex, Timeline.GetStartFrame(element.TrackIndex) + element.LocalFrame, element.Pose) : [];
            element = element with { Priority = hostPriority, Pose = element.Pose with { Position = new(p.X + x, p.Y + y) },
                Trail = trail.Select(t => t with { Priority = hostPriority, Pose = t.Pose with { Position = new(t.Pose.Position.X + x, t.Pose.Position.Y + y) } }).ToArray() };
        }
        return new(element, !repeat && elapsedFrame >= Timeline.DurationFrames, GetOwnedProperties(kind));
    }
}
