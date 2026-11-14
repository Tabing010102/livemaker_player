using System.Numerics;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player;

public sealed partial class ScenePresenter
{
    private readonly Dictionary<(CinemaText, float), TextLayoutResult> cinemaText = [];
    private readonly HashSet<string> cinemaGaps = new(StringComparer.Ordinal);

    private void AddObjectCinema(List<PresentationItem> items, SceneObject owner, SceneCinema cinema, Vector2 origin, RectF? clip)
    {
        int first = items.Count;
        AddCinema(items, cinema, origin, clip);
        float brightness = cinema.MotionState?.OwnedProperties.HasFlag(MotionOwnedProperties.Brightness) == true
            ? 1 : Math.Clamp(owner.Get(PropertyType.PR_BRIGHTNESS).AsInt(), 0, 255) / 255f;
        for (int i = first; i < items.Count; i++) items[i] = items[i] with { Brightness = items[i].Brightness * brightness };
    }

    private void AddCinema(List<PresentationItem> items, SceneCinema cinema, Vector2 origin, RectF? inheritedClip)
    {
        if (cinema.Motion is not null)
        {
            if (cinema.MotionState?.Element is { } motion) AddElement(items, cinema, motion, origin, inheritedClip);
            return;
        }
        var doc = cinema.Timeline.Document;
        var bounds = new RectF(origin.X, origin.Y, doc.Width, doc.Height);
        var clip = Intersect(inheritedClip, bounds);
        List<PresentationItem> Surface(int surface)
        {
            var result = new List<PresentationItem>();
            if (doc.BackgroundColor >= 0) result.Add(new SolidItem(bounds, VmTextMeasurer.Color(doc.BackgroundColor)) { Clip = clip });
            foreach (var element in cinema.Snapshot.Elements.Where(e => e.Surface == surface)) AddElement(result, cinema, element, origin, clip);
            return result;
        }
        if (cinema.Snapshot.Wipes.LastOrDefault() is { } wipe)
        {
            if (wipe.Parameters.Type is < 0 or > 38) Gap("wipe:" + wipe.Parameters.Type);
            items.Add(new CinemaTransitionItem(new(Surface(wipe.FromSurface)), new(Surface(wipe.ToSurface)), bounds,
                wipe.Parameters.Type, (float)wipe.Progress, wipe.Parameters.Source, wipe.Parameters.Parameter0, wipe.Parameters.Parameter1, wipe.Parameters.Flag0 != 0)
            { Clip = clip, DurationMs = wipe.DurationFrames * 1000f / 60,
                Mask = wipe.Parameters.Type is >= 19 and <= 21 && wipe.Parameters.Source.Length > 0 ? media.TransitionMask(cinema.ResolveResource(wipe.Parameters.Source)) : null });
        }
        else items.AddRange(Surface(cinema.Snapshot.PrimarySurface));
    }

    private void AddElement(List<PresentationItem> items, SceneCinema cinema, CinemaElement element, Vector2 origin, RectF? inheritedClip)
    {
        var pose = element.Pose;
        foreach (var previous in element.Trail) AddElement(items, cinema, previous, origin, inheritedClip);
        var transform = Matrix3x2.CreateTranslation(-pose.Pivot.X, -pose.Pivot.Y)
            * Matrix3x2.CreateScale((float)pose.ScaleX, (float)pose.ScaleY)
            * Matrix3x2.CreateRotation((float)(pose.RotationDegrees * Math.PI / 180))
            * Matrix3x2.CreateTranslation(origin + new Vector2(pose.Position.X, pose.Position.Y));
        var clip = pose.Clip is { } c ? Intersect(inheritedClip, new(origin.X + c.X, origin.Y + c.Y, c.Width, c.Height)) : inheritedClip;
        void Add(PresentationItem item) => items.Add(item with { Alpha = pose.Blend.NativeAlpha, Brightness = pose.NativeBrightness / 255f, Transform = transform, Clip = Intersect(clip, item.Clip) });
        switch (element.Content)
        {
            case CinemaProceduralState procedural:
                var simulation = cinema.Effects?.Get(element.RootTrackIndex);
                if (simulation?.Fire is { Image: { } fireImage } fire)
                    Add(new SpriteItem(fireImage, new(0, 0, fireImage.Width, fireImage.Height)) { TextureRevision = fire.Revision });
                else if (simulation?.Particles is { } particles)
                {
                    string sourcePath = cinema.ResolveResource(procedural.Source);
                    if (vm.ParticleMotionTimeline(sourcePath) is { } motionTimeline)
                    {
                        var motionItems = new List<PresentationItem>();
                        DrawParticleMotion(motionItems, particles, sourcePath, motionTimeline, Vector2.Zero, null, procedural.RepeatedImage);
                        foreach (var child in motionItems) items.Add(child with { Transform = child.Transform * transform, Clip = Intersect(clip, child.Clip) });
                    }
                    else Add(ParticleBatch(particles, sourcePath));
                }
                break;
            case CinemaImageState image:
                var pixels = media.Image(cinema.ResolveResource(image.Source), image.FrameIndex);
                if (pixels is null) return;
                var source = new RectF(0, 0, pose.FlipX ? -pixels.Width : pixels.Width, pose.FlipY ? -pixels.Height : pixels.Height);
                if (image.Tile is not { } tile) Add(new SpriteItem(pixels, new(0, 0, pixels.Width, pixels.Height), source));
                else
                {
                    float dx = pixels.Width + tile.Spacing.X, dy = pixels.Height + tile.Spacing.Y;
                    if (dx <= 0 || dy <= 0) return;
                    var a = Vector2.Transform(Vector2.Zero, transform); var b = Vector2.Transform(new(tile.Width, tile.Height), transform);
                    clip = Intersect(clip, new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)));
                    float sx = ((tile.Scroll.X % dx) + dx) % dx, sy = ((tile.Scroll.Y % dy) + dy) % dy;
                    int count = 0;
                    for (float y = -sy; y < tile.Height && count < 100000; y += dy)
                        for (float x = -sx; x < tile.Width && count < 100000; x += dx, count++) Add(new SpriteItem(pixels, new(x, y, pixels.Width, pixels.Height), source));
                }
                break;
            case CinemaBoxState box:
                var rect = new RectF(0, 0, box.Width, box.Height);
                if (box.Width <= 0 || box.Height <= 0) return;
                float border = Math.Clamp(box.BorderWidth, 0, Math.Min(box.Width, box.Height) / 2f);
                if (border == 0) Add(new SolidItem(rect, VmTextMeasurer.Color(box.Color)));
                else
                {
                    var edge = VmTextMeasurer.Color(box.BorderColor);
                    Add(new SolidItem(new(0, 0, box.Width, border), edge)); Add(new SolidItem(new(0, box.Height - border, box.Width, border), edge));
                    Add(new SolidItem(new(0, border, border, box.Height - 2 * border), edge)); Add(new SolidItem(new(box.Width - border, border, border, box.Height - 2 * border), edge));
                    Add(new SolidItem(new(border, border, box.Width - 2 * border, box.Height - 2 * border), VmTextMeasurer.Color(box.Color)));
                }
                break;
            case CinemaTextState words:
                var style = words.Style;
                if (!cinemaText.TryGetValue((style, text.OutputScale), out var layout))
                {
                    var font = new TextStyle { FontFamily = style.FontName.Length == 0 ? "MS Gothic" : style.FontName, Size = Math.Max(1, Math.Abs(style.FontSize)),
                        Color = VmTextMeasurer.Color(style.Color), Bold = (style.FontStyle & 1) != 0, Italic = (style.FontStyle & 2) != 0,
                        Underline = (style.FontStyle & 4) != 0, Strikeout = (style.FontStyle & 8) != 0 };
                    layout = new TextLayout(fonts).Layout([new TextRun(style.Text, font)], new(Math.Max(1, cinema.Timeline.Document.Width), OutputScale: text.OutputScale) { Wrap = false });
                    if (cinemaText.Count >= 256) cinemaText.Clear();
                    cinemaText[(style, text.OutputScale)] = layout;
                }
                Add(new TextItem(layout, Vector2.Zero));
                break;
        }
    }

    private void Gap(string feature)
    {
        if (cinemaGaps.Add(feature)) vm.ReportUnimplemented("cinema-render", feature);
    }
}
