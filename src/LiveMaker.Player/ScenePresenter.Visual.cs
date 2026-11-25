using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player;

public sealed partial class ScenePresenter
{
    private readonly ConditionalWeakTable<RgbaImage, Dictionary<MapRegion, RgbaImage>> mapMasks = new();
    private readonly ConditionalWeakTable<CinemaTimeline, SceneCinema> particleCinemas = new();
    private ParticleBatchItem ParticleBatch(ParticleSimulation particles, string source)
    {
        var sprites = new List<(ParticleSprite Sprite, int Priority)>(particles.Particles.Count);
        foreach (var particle in particles.Particles)
        {
            var pose = particles.Pose(particle);
            var image = media.Image(source, vm.VisualFrameIndex(source, pose.AgeMs));
            if (image is null) continue;
            sprites.Add((new(image, new((float)pose.X, (float)pose.Y, image.Width * (float)pose.Scale, image.Height * (float)pose.Scale), (float)pose.Rotation), pose.Priority));
        }
        return new(sprites.OrderBy(p => p.Priority).Select(p => p.Sprite).ToArray());
    }
    private void DrawParticles(List<PresentationItem> items, SceneObject obj, Vector2 origin, RectF? clip, int alpha, float brightness)
    {
        if (obj.Visual?.Particles is not { } particles) return;
        string source = obj.Get(PropertyType.PR_SOURCE).AsString();
        clip = Intersect(clip, new(origin.X, origin.Y, Math.Max(0, obj.Get(PropertyType.PR_WIDTH).AsInt()), Math.Max(0, obj.Get(PropertyType.PR_HEIGHT).AsInt())));
        if (obj.Visual.ParticleMotionSource is { } motion)
        {
            DrawParticleMotion(items, particles, source, motion, origin, clip);
            return;
        }
        items.Add(ParticleBatch(particles, source) with { Transform = Matrix3x2.CreateTranslation(origin), Clip = clip, Alpha = alpha, Brightness = brightness });
    }
    private void DrawParticleMotion(List<PresentationItem> items, ParticleSimulation particles, string source, CinemaTimeline motion, Vector2 origin, RectF? clip, bool repeat = true)
    {
        var state = particleCinemas.GetValue(motion, _ => new(source, motion, vm.Now));
        foreach (var particle in particles.Particles)
        {
            var p = particles.Pose(particle);
            long frame = p.AgeMs * 60 / 1000;
            if (repeat && frame >= motion.DurationFrames && motion.DurationFrames > 0)
                frame = frame % (motion.DurationFrames - motion.RepeatStartFrame) + motion.RepeatStartFrame;
            var evaluated = state.Motion!.EvaluateFrame(frame, new((int)p.X, (int)p.Y));
            if (evaluated.Element is { } element) AddElement(items, state, element, origin, clip);
        }
    }
    private void DrawTrail(List<PresentationItem> items, SceneObject obj, Vector2 origin, RectF? clip, float brightness)
    {
        if (obj.Visual is not { Trail.Count: > 0 } visual) return;
        int span = obj.Get(PropertyType.PR_BLURDELAY).AsInt(); if (span <= 0) return;
        foreach (var sample in visual.Trail)
        {
            long age = visual.ElapsedMs - sample.AtMs;
            if (age <= 0 || age > span) continue;
            var image = media.Image(obj.Get(PropertyType.PR_SOURCE).AsString(), sample.Index); if (image is null) continue;
            double opacity = (1 - age / (double)span) / 2;
            long alpha = sample.Alpha > 255 ? 256 + (long)((sample.Alpha - 256) * opacity) : (long)(sample.Alpha * opacity);
            Vector2 pivot = new(obj.Get(PropertyType.PR_OFFSETX).AsInt(), obj.Get(PropertyType.PR_OFFSETY).AsInt());
            items.Add(new SpriteItem(image, new(origin.X + sample.X - pivot.X * (float)sample.ZoomX, origin.Y + sample.Y - pivot.Y * (float)sample.ZoomY,
                image.Width * (float)sample.ZoomX, image.Height * (float)sample.ZoomY))
            { Clip = clip, Alpha = alpha, Brightness = brightness, Rotation = (float)sample.Angle, RotationOrigin = pivot * new Vector2((float)sample.ZoomX, (float)sample.ZoomY) });
        }
    }
    private void DrawMap(List<PresentationItem> items, SceneObject obj, Vector2 position, RectF? clip, RectF? hitClip, int alpha, float brightness, bool updateHits)
    {
        var image = media.Image(obj.Get(PropertyType.PR_SOURCE).AsString(), obj.Get(PropertyType.PR_INDEX).AsInt());
        if (image is null) return;
        var bounds = new RectF(position.X, position.Y, image.Width, image.Height);
        items.Add(new SpriteItem(image, bounds) { Clip = clip, Alpha = alpha, Brightness = brightness });
        if (obj.ImageMap is not { } map) return;
        int active = obj.Control.ActiveIndex;
        if ((uint)active < map.Regions.Count && media.Image(obj.Get(PropertyType.PR_HOVERSOURCE).AsString(), obj.Get(PropertyType.PR_INDEX).AsInt()) is { } hover)
        {
            var region = map.Regions[active]; var masks = mapMasks.GetOrCreateValue(hover);
            if (!masks.TryGetValue(region, out var masked))
            {
                var pixels = hover.Pixels.ToArray();
                for (int y = 0; y < hover.Height; y++) for (int x = 0; x < hover.Width; x++)
                    if (!region.Contains(x, y)) pixels[(y * hover.Width + x) * 4 + 3] = 0;
                masks[region] = masked = new(hover.Width, hover.Height, pixels);
            }
            items.Add(new SpriteItem(masked, bounds) { Clip = clip, Alpha = alpha, Brightness = brightness });
        }
        if (updateHits && vm.IsInputAvailable(obj))
        {
            hits.Add(new(obj, bounds, hitClip));
            for (int i = map.Regions.Count - 1; i >= 0; i--)
                hits.Add(new(obj, bounds, hitClip, i) { MapRegion = map.Regions[i] });
        }
    }
    private sealed class MemoView { public int Caret = -1; public string Text = ""; }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SceneObject, MemoView> memoViews = new();

    private void DrawMemo(SceneObject obj, RectF bounds, RectF? clip, Action<PresentationItem> add, bool updateHits)
    {
        DrawBox(obj, bounds, add);
        var state = obj.Control.Edit; string value = obj.Get(PropertyType.PR_TEXT).AsString(); state.Select(value, state.Anchor, state.Caret);
        var style = text.Style(obj); bool focused = vm.FocusedControl == obj;
        float gutter = Math.Clamp(bounds.Width, 0, 17);
        var viewport = bounds with { Width = Math.Max(0, bounds.Width - gutter) };
        TextLayoutResult Layout(string s) => MemoLayout(s, style, Math.Max(1, viewport.Width - 4), obj.Get(PropertyType.PR_HALIGN).AsInt());
        var committed = Layout(value); var layout = focused && state.Composition.Length > 0 ? Layout(value.Insert(state.Caret, state.Composition)) : committed;
        int[] boundaries = StringInfo.ParseCombiningCharacters(value).Append(value.Length).ToArray();
        int index = Array.FindIndex(boundaries, b => b == state.Caret);
        Vector2 caret = committed.Carets[Math.Clamp(index, 0, committed.Carets.Count - 1)];
        float pageHeight = Math.Max(1, bounds.Height - 4);
        float lineHeight = fonts.EmptyRowHeight(style);
        float extent = Math.Max(layout.Size.Y, layout.Carets[^1].Y + lineHeight);
        float maxScroll = Math.Max(0, extent - pageHeight);
        bool seen = memoViews.TryGetValue(obj, out var view);
        view ??= memoViews.GetOrCreateValue(obj);
        // On first layout, even a restored zero offset is a viewport chosen independently of the caret.
        if (focused && (seen || !state.HasVerticalViewport) && (view.Caret != state.Caret || view.Text != value))
            state.ScrollY = Math.Clamp(state.ScrollY, caret.Y + lineHeight - Math.Max(lineHeight, pageHeight), caret.Y);
        view.Caret = focused ? state.Caret : -1; view.Text = value;
        state.ScrollY = Math.Clamp(state.ScrollY, 0, maxScroll);
        Vector2 origin = new(bounds.X + 2, bounds.Y + 2 - state.ScrollY);
        var content = Intersect(clip, viewport);
        if (focused && state.SelectionLength > 0)
            for (int i = 0; i + 1 < boundaries.Length && i + 1 < committed.Carets.Count; i++)
                if (boundaries[i] >= state.SelectionStart && boundaries[i] < state.SelectionStart + state.SelectionLength)
                {
                    var a = committed.Carets[i]; var b = committed.Carets[i + 1];
                    add(new SolidItem(new(origin.X + a.X, origin.Y + a.Y, b.Y == a.Y ? Math.Max(1, b.X - a.X) : 3, lineHeight), new(65, 100, 155)) { Clip = content });
                }
        add(new TextItem(layout, origin) { Clip = content });
        if (focused)
        {
            var point = origin + caret;
            if (vm.Now % 1000 < 500) add(new SolidItem(new(point.X, point.Y, 1, lineHeight), style.Color) { Clip = content });
            if (state.Composition.Length > 0) add(new SolidItem(new(point.X, point.Y + lineHeight, SingleLine(state.Composition, style).Size.X, 1), style.Color) { Clip = content });
            if (updateHits) EditCaret = (point, lineHeight);
        }
        if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, viewport, content, Text: committed, TextOrigin: origin) { MaxScroll = maxScroll });
        // TMemo uses ssVertical, including a disabled gutter when all lines fit.
        var bar = new RectF(bounds.X + viewport.Width, bounds.Y, gutter, bounds.Height);
        float arrow = Math.Max(0, Math.Min(gutter, bar.Height / 2));
        var track = new RectF(bar.X, bar.Y + arrow, gutter, Math.Max(0, bar.Height - 2 * arrow));
        float thumb = Math.Min(track.Height, Math.Max(8, track.Height * pageHeight / Math.Max(pageHeight, extent)));
        add(new SolidItem(bar, new(240, 240, 240)));
        foreach (bool down in new[] { false, true })
        {
            var button = new RectF(bar.X, down ? bar.Y + bar.Height - arrow : bar.Y, gutter, arrow);
            for (int i = 0; i < 3 && gutter >= 6 && arrow >= 6; i++)
                add(new SolidItem(new(button.X + gutter / 2 - i, button.Y + arrow / 2 + (down ? 1 - i : i - 1), 2 * i + 1, 1),
                    maxScroll > 0 ? new(80, 80, 80) : new(180, 180, 180)));
            BarHit(button, down ? ControlPart.Increase : ControlPart.Decrease);
        }
        if (maxScroll > 0)
        {
            var handle = new RectF(track.X, track.Y + (track.Height - thumb) * state.ScrollY / maxScroll, gutter, thumb);
            add(new SolidItem(handle, new(200, 200, 200))); BarHit(track, ControlPart.TrackBefore); BarHit(handle, ControlPart.Thumb);
        }
        void BarHit(RectF rect, ControlPart part)
        {
            if (maxScroll > 0 && updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, rect, clip)
            { Part = part, Track = track, ThumbLength = thumb, MaxScroll = maxScroll });
        }
    }
    private TextLayoutResult MemoLayout(string value, TextStyle style, float width, int alignment)
    {
        var layout = new TextLayout(fonts).Layout([new ControlFragment(TextControl.Paragraph) { Alignment = (TextAlignment)Math.Clamp(alignment, 0, 2) },
            new TextRun(value, style) { SourceIndices = Enumerable.Range(0, value.Length).ToArray() }],
            new(width, OutputScale: text.OutputScale) { EmptyLineHeight = fonts.EmptyRowHeight(style) });
        var carets = new List<Vector2>(); int element = 0, line = 0;
        Vector2 point = Vector2.Zero;
        foreach (int offset in StringInfo.ParseCombiningCharacters(value).Append(value.Length))
        {
            if (element < layout.Elements.Count && layout.Elements[element].Fragment.SourceIndex == offset)
            {
                while (layout.Lines[line].EndIndex <= element) line++; // soft wrap
                var glyph = layout.Elements[element++]; carets.Add(glyph.Position);
                point = glyph.Position + new Vector2(glyph.Size.X, 0); continue;
            }
            carets.Add(point);
            if (offset < value.Length) // A hard break (including CRLF) is one grapheme without a glyph.
            {
                var row = layout.Lines[line++]; point = new(0, row.Y + row.Height);
            }
        }
        return new(layout.Elements, layout.Lines, carets, layout.OutputScale, layout.Size);
    }
}
