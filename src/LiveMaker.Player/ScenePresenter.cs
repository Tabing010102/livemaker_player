using System.Globalization;
using System.Numerics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player;

public sealed record SceneHit(SceneObject Owner, RectF Bounds, RectF? Clip, int MenuIndex = -1, TextLayoutResult? Text = null, Vector2 TextOrigin = default)
{
    public RgbaImage? Mask { get; init; }
    public int MaskLevel { get; init; } = 128;
    public bool FlipX { get; init; }
    public bool FlipY { get; init; }
    public float Rotation { get; init; }
    public Vector2 RotationOrigin { get; init; }
    public ControlPart Part { get; init; }
    public RectF? Track { get; init; }
    public float ThumbLength { get; init; }
    public float MaxScroll { get; init; }
    public bool LinkOnly { get; init; }
    public Matrix3x2? LocalTransform { get; init; }
    public RectF? LocalBounds { get; init; }
    public MapRegion? MapRegion { get; init; }
    public IReadOnlyList<WaveHitTransform> Waves { get; init; } = [];
    public Vector2 Unwarp(Vector2 point)
    {
        for (int i = Waves.Count - 1; i >= 0; i--)
        { var w = Waves[i]; point.X -= MathF.Sin((point.Y - w.Top) * MathF.Tau / Math.Max(1, w.Wavelength) - w.Phase) * w.Amplitude; }
        return point;
    }
    public bool Contains(Vector2 p)
    {
        p = Unwarp(p);
        if (Clip is { } clip && !Inside(clip, p)) return false;
        var bounds = Bounds;
        if (LocalTransform is { } transform)
        {
            if (!Matrix3x2.Invert(transform, out var inverse)) return false;
            p = Vector2.Transform(p, inverse); bounds = LocalBounds ?? Bounds;
        }
        else
        {
            var origin = new Vector2(Bounds.X, Bounds.Y) + RotationOrigin;
            p = Vector2.Transform(p - origin, Matrix3x2.CreateRotation(-Rotation)) + origin;
        }
        if (!Inside(bounds, p)) return false;
        if (MapRegion is { } region && !region.Contains(p.X - bounds.X, p.Y - bounds.Y)) return false;
        if (LinkOnly && string.IsNullOrEmpty(Text?.HitTestLink(p - TextOrigin, Owner.TextPlayback is { } playback ? Text.VisibleCount(playback.GlyphIndex) : int.MaxValue))) return false;
        if (Mask is not { } image) return true;
        int x = Math.Clamp((int)((p.X - bounds.X) / bounds.Width * image.Width), 0, image.Width - 1);
        int y = Math.Clamp((int)((p.Y - bounds.Y) / bounds.Height * image.Height), 0, image.Height - 1);
        if (FlipX) x = image.Width - 1 - x;
        if (FlipY) y = image.Height - 1 - y;
        return image.Pixels[(y * image.Width + x) * 4 + 3] >= MaskLevel;
    }
    private static bool Inside(RectF r, Vector2 p) => p.X >= r.X && p.Y >= r.Y && p.X < r.X + r.Width && p.Y < r.Y + r.Height;
}
public readonly record struct WaveHitTransform(float Top, float Amplitude, float Wavelength, float Phase);

/// <summary>Flattens primary/back surfaces and builds hit regions in the same painter order.</summary>
public sealed partial class ScenePresenter(LmVm vm, GameMediaCache media, VmTextMeasurer text, FontProvider fonts)
{
    private readonly List<SceneHit> hits = [];
    private readonly Dictionary<SceneObject, Vector2> inputOrigins = [];
    internal bool TryGetInputOrigin(SceneObject item, out Vector2 origin) => inputOrigins.TryGetValue(item, out origin);
    public IReadOnlyList<SceneHit> Hits => hits;
    public SceneHit? Hover { get; set; }
    public bool Pressed { get; set; }
    public PresentationList Build(bool backSurface = false, bool updateHits = true)
    {
        var items = new List<PresentationItem>();
        var overlays = new List<PresentationItem>();
        if (updateHits) { hits.Clear(); inputOrigins.Clear(); }
        if (updateHits) EditCaret = null;
        Visit(backSurface ? SceneGraph.BackSurface : "", Vector2.Zero, null, null);
        items.AddRange(overlays);
        return new(items);

        void Visit(string parent, Vector2 origin, RectF? inheritedClip, RectF? hitClip)
        {
            foreach (var obj in vm.Scene.Children(parent))
            {
                if (!obj.Get(PropertyType.PR_VISIBLE).AsBool() || obj.Kind == SceneObjectKind.Cabinet) continue;
                int N(PropertyType p) => obj.Get(p).AsInt();
                var zoom = new Vector2((float)obj.Get(PropertyType.PR_FLOATZOOMX).AsFloat(), (float)obj.Get(PropertyType.PR_FLOATZOOMY).AsFloat());
                var local = new Vector2(N(PropertyType.PR_LEFT), N(PropertyType.PR_TOP));
                var plus = new Vector2(N(PropertyType.PR_PLUSX), N(PropertyType.PR_PLUSY));
                var position = origin + plus + (obj.Get(PropertyType.PR_POSZOOMED).AsBool() ? local * zoom : local) - new Vector2(N(PropertyType.PR_OFFSETX), N(PropertyType.PR_OFFSETY)) * zoom;
                if (updateHits) inputOrigins[obj] = position;
                var clip = inheritedClip;
                if (N(PropertyType.PR_CLIPWIDTH) > 0 && N(PropertyType.PR_CLIPHEIGHT) > 0)
                    clip = Intersect(clip, new(position.X + N(PropertyType.PR_CLIPLEFT), position.Y + N(PropertyType.PR_CLIPTOP), N(PropertyType.PR_CLIPWIDTH), N(PropertyType.PR_CLIPHEIGHT)));
                int alpha = Math.Clamp(N(PropertyType.PR_ALPHA), 0, 511);
                float brightness = Math.Clamp(N(PropertyType.PR_BRIGHTNESS), 0, 255) / 255f;
                var width = N(PropertyType.PR_WIDTH); var height = N(PropertyType.PR_HEIGHT);
                if (obj.Kind is SceneObjectKind.Caption or SceneObjectKind.CgCaption)
                { width = vm.GetProperty(obj.Name, PropertyType.PR_WIDTH).AsInt(); height = vm.GetProperty(obj.Name, PropertyType.PR_HEIGHT).AsInt(); }
                var bounds = new RectF(position.X, position.Y, width, height);
                if (obj.Kind == SceneObjectKind.Fire) bounds = bounds with { Width = N(PropertyType.PR_ORIGWIDTH) * zoom.X, Height = N(PropertyType.PR_ORIGHEIGHT) * zoom.Y };
                if (obj.Kind == SceneObjectKind.Wave)
                {
                    if (updateHits && vm.IsInputAvailable(obj) && HasMouseEvents(obj)) hits.Add(new(obj, bounds, hitClip));
                    int firstHit = hits.Count;
                    int first = items.Count;
                    Visit(obj.Name, position, Intersect(clip, bounds), Intersect(hitClip, bounds));
                    var children = items.GetRange(first, items.Count - first); items.RemoveRange(first, items.Count - first);
                    float phase = (float)((obj.Visual?.ElapsedMs ?? 0) % Math.Max(1, N(PropertyType.PR_DELAY))) * MathF.Tau / Math.Max(1, N(PropertyType.PR_DELAY));
                    items.Add(new WaveItem(new(children), bounds, N(PropertyType.PR_AMP), N(PropertyType.PR_WAVELEN), phase) { Clip = clip });
                    for (int i = firstHit; i < hits.Count; i++) hits[i] = hits[i] with { Waves = [.. hits[i].Waves, new(position.Y, N(PropertyType.PR_AMP), N(PropertyType.PR_WAVELEN), phase)] };
                    continue;
                }
                RgbaImage? hitImage = null;
                void Add(PresentationItem item) => items.Add(item with { Clip = Intersect(clip, item.Clip), Alpha = alpha, Brightness = brightness });
                void Sprite(string source, RectF? destination = null)
                {
                    var image = media.Image(source, obj.Kind == SceneObjectKind.Button ? obj.Control.Animation.Frame : N(PropertyType.PR_INDEX));
                    if (image is null) return;
                    hitImage = image;
                    var rect = destination ?? new(position.X, position.Y, (width > 0 ? width : image.Width) * zoom.X, (height > 0 ? height : image.Height) * zoom.Y);
                    if (destination is null) bounds = rect;
                    var sourceRect = new RectF(0, 0, N(PropertyType.PR_FLIPH) != 0 ? -image.Width : image.Width, N(PropertyType.PR_FLIPV) != 0 ? -image.Height : image.Height);
                    Add(new SpriteItem(image, rect, sourceRect) { Rotation = (float)obj.Get(PropertyType.PR_FLOATANGLE).AsFloat(), RotationOrigin = new Vector2(N(PropertyType.PR_OFFSETX), N(PropertyType.PR_OFFSETY)) * zoom });
                }
                void Hit(RectF rect, int index = -1, TextLayoutResult? layout = null, Vector2 textOrigin = default)
                {
                    if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, rect, hitClip, index, layout, textOrigin)
                    {
                        Mask = obj.Get(PropertyType.PR_CAPTUREMASK).AsBool() ? hitImage : null, MaskLevel = Math.Clamp(N(PropertyType.PR_CAPMASKLEVEL), 1, 255),
                        FlipX = N(PropertyType.PR_FLIPH) != 0, FlipY = N(PropertyType.PR_FLIPV) != 0,
                        Rotation = (float)obj.Get(PropertyType.PR_FLOATANGLE).AsFloat(), RotationOrigin = new Vector2(N(PropertyType.PR_OFFSETX), N(PropertyType.PR_OFFSETY)) * zoom
                    });
                }
                string source = obj.Get(PropertyType.PR_SOURCE).AsString();
                bool hover = Hover?.Owner == obj;
                bool controlMotion = obj.Kind == SceneObjectKind.Button && obj.Control.Animation.Cinema is not null;
                if (controlMotion) AddControlMotion(items, obj, obj.Control.Animation.Cinema!, origin + plus, inheritedClip, hitClip, -1, updateHits);
                else if (obj.Cinema is { } cinema && obj.Kind != SceneObjectKind.Button)
                    AddObjectCinema(items, obj, cinema, cinema.Motion is null ? position : origin + plus, cinema.Motion is null ? clip : inheritedClip);
                else switch (obj.Kind)
                {
                    case SceneObjectKind.Particle:
                        DrawParticles(items, obj, position, clip, alpha, brightness); break;
                    case SceneObjectKind.Fire:
                        if (obj.Visual?.Fire is { Image: { } fireImage } fire)
                            Add(new SpriteItem(fireImage, bounds) { TextureRevision = fire.Revision });
                        break;
                    case SceneObjectKind.MapImage:
                        DrawMap(items, obj, position, clip, hitClip, alpha, brightness, updateHits); break;
                    case SceneObjectKind.Memo:
                        DrawMemo(obj, bounds, hitClip, Add, updateHits); break;
                    case SceneObjectKind.Box:
                        if (source.Length > 0 && !source.StartsWith('$')) Sprite(source);
                        else DrawBox(obj, bounds, Add);
                        break;
                    case SceneObjectKind.Tile:
                        var tile = media.Image(source, N(PropertyType.PR_INDEX));
                        if (tile is null) break;
                        float tw = tile.Width * zoom.X, th = tile.Height * zoom.Y;
                        float dx = N(PropertyType.PR_DISTANCEX) > 0 ? N(PropertyType.PR_DISTANCEX) * zoom.X : tw;
                        float dy = N(PropertyType.PR_DISTANCEY) > 0 ? N(PropertyType.PR_DISTANCEY) * zoom.Y : th;
                        if (dx < 1 || dy < 1) break;
                        float sx = ((N(PropertyType.PR_SCROLLX) % dx) + dx) % dx, sy = ((N(PropertyType.PR_SCROLLY) % dy) + dy) % dy;
                        var tileClip = Intersect(clip, bounds);
                        int tiles = 0;
                        for (float ty = position.Y - sy; ty < position.Y + height && tiles < 100000; ty += dy)
                            for (float tx = position.X - sx; tx < position.X + width && tiles < 100000; tx += dx, tiles++)
                                Add(new SpriteItem(tile, new(tx, ty, tw, th)) { Clip = tileClip });
                        break;
                    case SceneObjectKind.Image: case SceneObjectKind.Button:
                    case SceneObjectKind.Cinema:
                        if (source.StartsWith('$')) Add(new SolidItem(bounds, SourceColor(source)));
                        else
                        {
                            if (obj.Kind == SceneObjectKind.Image) DrawTrail(items, obj, origin + plus, clip, brightness);
                            Sprite(obj.Kind == SceneObjectKind.Button ? ControlVisual.ButtonSource(obj) : source);
                        }
                        if (obj.Kind == SceneObjectKind.Button && obj.Get(PropertyType.PR_TEXT).AsString().Length > 0)
                        {
                            var label = SingleLine(obj.Get(PropertyType.PR_TEXT).AsString(), text.Style(obj));
                            Add(new TextItem(label, new(bounds.X + (bounds.Width - label.Size.X) / 2, bounds.Y + (bounds.Height - label.Size.Y) / 2)));
                        }
                        break;
                    case SceneObjectKind.Movie:
                        if (vm.Video.GetFrame(obj.Name) is { } movie)
                        {
                            bounds = new(position.X, position.Y, (width > 0 ? width : movie.Width) * zoom.X, (height > 0 ? height : movie.Height) * zoom.Y);
                            if (obj.Get(PropertyType.PR_OVERLAY).AsBool()) overlays.Add(new SpriteItem(movie, bounds));
                            else Add(new SpriteItem(movie, bounds, new(0, 0, N(PropertyType.PR_FLIPH) != 0 ? -movie.Width : movie.Width, N(PropertyType.PR_FLIPV) != 0 ? -movie.Height : movie.Height))
                                { Rotation = (float)obj.Get(PropertyType.PR_FLOATANGLE).AsFloat(), RotationOrigin = new Vector2(N(PropertyType.PR_OFFSETX), N(PropertyType.PR_OFFSETY)) * zoom });
                        }
                        if (HasMouseEvents(obj)) Hit(bounds);
                        break;
                    case SceneObjectKind.Edit:
                        DrawEdit(obj, bounds, hitClip, Add, updateHits);
                        break;
                    case SceneObjectKind.Slider: case SceneObjectKind.Scrollbar: case SceneObjectKind.Gauge:
                        DrawNumeric(obj, position, hitClip, Add, updateHits);
                        var numericSize = vm.GetControlSize(obj);
                        bounds = bounds with { Width = numericSize.Width, Height = numericSize.Height };
                        break;
                    case SceneObjectKind.CgCaption:
                        var caption = CgCaptionLayout.Create(obj);
                        var atlas = media.Image(source, N(PropertyType.PR_INDEX));
                        if (atlas is not null && caption.GlyphWidth > 0 && caption.GlyphHeight > 0)
                        {
                            int columns = atlas.Width / caption.GlyphWidth;
                            if (columns > 0)
                                foreach (var cell in caption.Cells)
                                {
                                    int x = cell.Index % columns * caption.GlyphWidth, y = cell.Index / columns * caption.GlyphHeight;
                                    if (y + caption.GlyphHeight > atlas.Height) continue;
                                    Add(new SpriteItem(atlas, new(position.X + cell.X, position.Y + cell.Y, caption.GlyphWidth, caption.GlyphHeight),
                                        new(x, y, caption.GlyphWidth, caption.GlyphHeight)));
                                }
                        }
                        Hit(bounds);
                        break;
                    case SceneObjectKind.Caption:
                        var captionText = text.Layout(obj);
                        var captionTransform = Matrix3x2.CreateScale(zoom)
                            * Matrix3x2.CreateRotation((float)obj.Get(PropertyType.PR_FLOATANGLE).AsFloat())
                            * Matrix3x2.CreateTranslation(position + new Vector2(N(PropertyType.PR_OFFSETX), N(PropertyType.PR_OFFSETY)) * zoom);
                        captionTransform = Matrix3x2.CreateTranslation(-N(PropertyType.PR_OFFSETX), -N(PropertyType.PR_OFFSETY)) * captionTransform;
                        Add(new TextItem(captionText, Vector2.Zero) { Transform = captionTransform });
                        bounds = new(position.X, position.Y, width * zoom.X, height * zoom.Y); Hit(bounds);
                        break;
                    case SceneObjectKind.Message:
                        var layout = text.Layout(obj);
                        var textClip = Intersect(clip, bounds with { Height = height > 0 ? height : vm.Height });
                        if (obj.TextPlayback is { DisplayOnly: true, ViewHeight: > 0 } view)
                            textClip = Intersect(textClip, bounds with { Height = view.ViewHeight });
                        var textPosition = position - new Vector2(0, obj.TextPlayback?.ScrollY ?? 0);
                        Add(new TextItem(layout, textPosition)
                        {
                            RevealProgress = obj.TextPlayback is { } playback ? layout.VisibleCount(playback.GlyphIndex) : float.PositiveInfinity,
                            Opacities = obj.TextPlayback is { } fading ? layout.Elements.Where(e => !e.IsRuby).Select(e => fading.Opacity(Math.Max(e.Fragment.SourceIndex, e.Fragment.EndSourceIndex), vm.Now, N(PropertyType.PR_DELAY))).ToArray() : null,
                            Clip = textClip, HoverLink = hover ? Hover?.Text?.HitTestLink(lastMouse - Hover.TextOrigin, obj.TextPlayback is { } visible ? layout.VisibleCount(visible.GlyphIndex) : int.MaxValue) : null,
                            LinkColor = VmTextMeasurer.Color(N(PropertyType.PR_FONTLINKCOLOR)), HoverLinkColor = VmTextMeasurer.Color(N(PropertyType.PR_FONTHOVERCOLOR))
                        });
                        Hit(bounds with { Height = height > 0 ? height : Math.Max(1, layout.Size.Y) }, layout: layout, textOrigin: textPosition);
                        if (updateHits && vm.IsInputAvailable(obj) && obj.Get(PropertyType.PR_CAPTURELINK).AsBool() && hits.LastOrDefault()?.Owner == obj)
                            hits[^1] = hits[^1] with { LinkOnly = true };
                        break;
                    case SceneObjectKind.Menu:
                        bounds = DrawMenu(obj, bounds, hitClip, Add, updateHits);
                        break;
                    case SceneObjectKind.PreviewMenu:
                        var menu = media.Menu(source);
                        if (menu is null) break;
                        clip = Intersect(clip, bounds); // LPM items are native children of the menu.
                        var menuHitClip = Intersect(hitClip, bounds);
                        for (int i = 0; i < menu.Buttons.Count && i < obj.MenuItems.Count; i++)
                        {
                            var state = obj.MenuItems[i]; if (!state.Visible) continue;
                            var b = menu.Buttons[i];
                            bool active = obj.Control.ActiveIndex == i;
                            if (obj.PreviewSelection is { } selection && selection.Index == i && (!selection.Complete || state.Settled))
                            {
                                if (selection.Cinema is { } selectedCinema) AddControlMotion(items, obj, selectedCinema, position, clip, menuHitClip, i, updateHits);
                                else if (media.Image(selection.Source, selection.FrameIndex) is { } selectedImage)
                                {
                                    var selectedBounds = new RectF(position.X + b.Left, position.Y + b.Top, selectedImage.Width, selectedImage.Height);
                                    Add(new SpriteItem(selectedImage, selectedBounds));
                                    if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, selectedBounds, menuHitClip, i)
                                    { Mask = b.Number("CapMask") != 0 ? selectedImage : null, MaskLevel = Math.Clamp(b.Number("CapMaskLevel", 128), 1, 255) });
                                }
                                continue;
                            }
                            if (state.Animation.Cinema is { } stateCinema)
                            { AddControlMotion(items, obj, stateCinema, position, clip, menuHitClip, i, updateHits); continue; }
                            string imageSource = ControlVisual.ItemSource(b, state, active);
                            var image = media.Image(ControlVisual.Relative(source, imageSource), state.Animation.Frame);
                            if (image is null) continue;
                            var rect = new RectF(position.X + b.Left, position.Y + b.Top, image.Width, image.Height);
                            Add(new SpriteItem(image, rect));
                            if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, rect, menuHitClip, i)
                            { Mask = b.Number("CapMask") != 0 ? image : null, MaskLevel = Math.Clamp(b.Number("CapMaskLevel", 128), 1, 255) });
                            var preview = media.Image(ControlVisual.Relative(source, ControlVisual.PreviewSource(b, state, active)), state.Animation.Frame);
                            if (preview is not null) Add(new SpriteItem(preview, new(position.X + b.PreviewLeft, position.Y + b.PreviewTop, preview.Width, preview.Height)));
                        }
                        break;
                }
                if (obj.Kind == SceneObjectKind.Button && !controlMotion || obj.Kind is SceneObjectKind.Box or SceneObjectKind.Image or SceneObjectKind.Tile or SceneObjectKind.Fire or SceneObjectKind.Particle && HasMouseEvents(obj)) Hit(bounds);
                var childBounds = bounds;
                if (obj.Kind is SceneObjectKind.Button or SceneObjectKind.Image or SceneObjectKind.Caption)
                {
                    float radians = (float)obj.Get(PropertyType.PR_FLOATANGLE).AsFloat();
                    if (radians != 0) childBounds = RotatedBounds(bounds, radians, position + new Vector2(N(PropertyType.PR_OFFSETX), N(PropertyType.PR_OFFSETY)) * zoom);
                }
                // Native VMT+70 gates both traversals. PR_CLIP* narrows the paint scissor only.
                Visit(obj.Name, position, Intersect(clip, childBounds), Intersect(hitClip, childBounds));
            }
        }
    }
    private Vector2 lastMouse;
    private static RectF RotatedBounds(RectF rect, float radians, Vector2 pivot)
    {
        var rotation = Matrix3x2.CreateRotation(radians, pivot);
        var a = Vector2.Transform(new(rect.X, rect.Y), rotation);
        var b = Vector2.Transform(new(rect.X + rect.Width, rect.Y), rotation);
        var c = Vector2.Transform(new(rect.X, rect.Y + rect.Height), rotation);
        var d = b + c - a;
        var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d)); var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return new(min.X, min.Y, max.X - min.X, max.Y - min.Y);
    }
    public SceneHit? HitTest(Vector2 point, int button = 0)
    {
        lastMouse = point;
        return hits.LastOrDefault(h => vm.IsInputAvailable(h.Owner) && h.Contains(point) && h.Owner.Get(PropertyType.PR_IGNOREMOUSE).AsInt() != 1
            && !(button == 1 && h.Owner.Get(PropertyType.PR_IGNOREMOUSE).AsInt() is 2 or 3)
            && !(button == 2 && h.Owner.Get(PropertyType.PR_IGNOREMOUSE).AsInt() is 2 or 4));
    }
    public SceneHit? ConfirmTarget() => hits.FirstOrDefault(h => h.MenuIndex >= 0 && h.Owner.MenuItems[h.MenuIndex].Enabled && vm.IsInputAvailable(h.Owner) && (h.Owner.Kind == SceneObjectKind.Menu || h.Owner.Get(PropertyType.PR_HANDLEKEY).AsBool()))
        ?? hits.LastOrDefault(h => h.Owner.TextPlayback is not null);
    public static RectF? Intersect(RectF? a, RectF? b)
    {
        if (a is null) return b; if (b is null) return a;
        float x = Math.Max(a.Value.X, b.Value.X), y = Math.Max(a.Value.Y, b.Value.Y);
        return new(x, y, Math.Max(0, Math.Min(a.Value.X + a.Value.Width, b.Value.X + b.Value.Width) - x), Math.Max(0, Math.Min(a.Value.Y + a.Value.Height, b.Value.Y + b.Value.Height) - y));
    }
    private static TextColor SourceColor(string source) => VmTextMeasurer.Color(int.Parse(source.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    private void DrawMenuFrame(SceneObject obj, RectF bounds, Action<PresentationItem> add)
    {
        PropertyType[] ids = [PropertyType.PR_BORDERSOURCETL, PropertyType.PR_BORDERSOURCETC, PropertyType.PR_BORDERSOURCETR,
            PropertyType.PR_BORDERSOURCECL, PropertyType.PR_BORDERSOURCECC, PropertyType.PR_BORDERSOURCECR,
            PropertyType.PR_BORDERSOURCEBL, PropertyType.PR_BORDERSOURCEBC, PropertyType.PR_BORDERSOURCEBR];
        var parts = ids.Select(p => media.Image(obj.Get(p).AsString())).ToArray();
        if (parts.All(p => p is null)) return;
        float left = Math.Min(bounds.Width / 2, parts[0]?.Width ?? parts[3]?.Width ?? 0), right = Math.Min(bounds.Width / 2, parts[2]?.Width ?? parts[5]?.Width ?? 0);
        float top = Math.Min(bounds.Height / 2, parts[0]?.Height ?? parts[1]?.Height ?? 0), bottom = Math.Min(bounds.Height / 2, parts[6]?.Height ?? parts[7]?.Height ?? 0);
        float[] xs = [bounds.X, bounds.X + left, bounds.X + bounds.Width - right], ys = [bounds.Y, bounds.Y + top, bounds.Y + bounds.Height - bottom];
        float[] ws = [left, bounds.Width - left - right, right], hs = [top, bounds.Height - top - bottom, bottom];
        for (int i = 0; i < 9; i++) if (parts[i] is { } part && ws[i % 3] > 0 && hs[i / 3] > 0)
        {
            var cell = new RectF(xs[i % 3], ys[i / 3], ws[i % 3], hs[i / 3]);
            int horizontal = obj.Get((PropertyType)((int)PropertyType.PR_BORDERHALIGNT + i / 3)).AsInt();
            int vertical = obj.Get((PropertyType)((int)PropertyType.PR_BORDERVALIGNL + i % 3)).AsInt();
            TileImage(part, cell, horizontal, vertical, add);
        }
    }
}
