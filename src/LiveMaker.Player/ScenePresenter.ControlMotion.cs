using System.Numerics;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player;

public sealed partial class ScenePresenter
{
    private void AddControlMotion(List<PresentationItem> items, SceneObject owner, SceneCinema cinema, Vector2 origin, RectF? clip, RectF? hitClip, int index, bool updateHits)
    {
        AddObjectCinema(items, owner, cinema, origin, clip);
        if (!updateHits || !vm.IsInputAvailable(owner)) return;
        var element = cinema.MotionState?.Element ?? cinema.Snapshot.Elements.LastOrDefault();
        if (element is null) return;
        var pose = element.Pose;
        RgbaImage? pixels = element.Content is CinemaImageState image ? media.Image(cinema.ResolveResource(image.Source), image.FrameIndex) : null;
        int width = pixels?.Width ?? (element.Content is CinemaBoxState box ? box.Width : cinema.Timeline.Document.Width);
        int height = pixels?.Height ?? (element.Content is CinemaBoxState rect ? rect.Height : cinema.Timeline.Document.Height);
        var transform = Matrix3x2.CreateTranslation(-pose.Pivot.X, -pose.Pivot.Y) * Matrix3x2.CreateScale((float)pose.ScaleX, (float)pose.ScaleY)
            * Matrix3x2.CreateRotation((float)(pose.RotationDegrees * Math.PI / 180)) * Matrix3x2.CreateTranslation(origin + new Vector2(pose.Position.X, pose.Position.Y));
        Vector2[] corners = [Vector2.Zero, new(width, 0), new(width, height), new(0, height)];
        var points = corners.Select(p => Vector2.Transform(p, transform)).ToArray();
        float x = points.Min(p => p.X), y = points.Min(p => p.Y);
        var bounds = new RectF(x, y, points.Max(p => p.X) - x, points.Max(p => p.Y) - y);
        var definition = index >= 0 ? owner.PreviewMenu?.Buttons.ElementAtOrDefault(index) : null;
        bool mask = definition is null ? owner.Get(PropertyType.PR_CAPTUREMASK).AsBool() : definition.Number("CapMask") != 0;
        int level = definition?.Number("CapMaskLevel", 128) ?? owner.Get(PropertyType.PR_CAPMASKLEVEL).AsInt();
        if (pose.Clip is { } c) hitClip = Intersect(hitClip, new(origin.X + c.X, origin.Y + c.Y, c.Width, c.Height));
        hits.Add(new(owner, bounds, hitClip, index) { LocalTransform = transform, LocalBounds = new(0, 0, width, height), Mask = mask ? pixels : null,
            MaskLevel = Math.Clamp(level, 1, 255), FlipX = pose.FlipX, FlipY = pose.FlipY });
    }
}
