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
    public bool Contains(Vector2 p) => Inside(Bounds, p) && (Clip is null || Inside(Clip.Value, p));
    private static bool Inside(RectF r, Vector2 p) => p.X >= r.X && p.Y >= r.Y && p.X < r.X + r.Width && p.Y < r.Y + r.Height;
}

/// <summary>Flattens primary/back surfaces and builds hit regions in the same painter order.</summary>
public sealed partial class ScenePresenter(LmVm vm, GameMediaCache media, VmTextMeasurer text, FontProvider fonts)
{
    private readonly List<SceneHit> hits = [];
    public IReadOnlyList<SceneHit> Hits => hits;
    public SceneHit? Hover { get; set; }
    public bool Pressed { get; set; }
    public PresentationList Build(bool backSurface = false, bool updateHits = true)
    {
        var items = new List<PresentationItem>();
        if (updateHits) hits.Clear();
        Visit(backSurface ? SceneGraph.BackSurface : "", Vector2.Zero, null);
        return new(items);

        void Visit(string parent, Vector2 origin, RectF? inheritedClip)
        {
            foreach (var obj in vm.Scene.Children(parent))
            {
                if (!obj.Get(PropertyType.PR_VISIBLE).AsBool() || obj.Kind == SceneObjectKind.Cabinet) continue;
                int N(PropertyType p) => obj.Get(p).AsInt();
                var zoom = new Vector2((float)obj.Get(PropertyType.PR_FLOATZOOMX).AsFloat(), (float)obj.Get(PropertyType.PR_FLOATZOOMY).AsFloat());
                var local = new Vector2(N(PropertyType.PR_LEFT), N(PropertyType.PR_TOP));
                var plus = new Vector2(N(PropertyType.PR_PLUSX), N(PropertyType.PR_PLUSY));
                var position = origin + plus + (obj.Get(PropertyType.PR_POSZOOMED).AsBool() ? local * zoom : local) - new Vector2(N(PropertyType.PR_OFFSETX), N(PropertyType.PR_OFFSETY)) * zoom;
                var clip = inheritedClip;
                if (N(PropertyType.PR_CLIPWIDTH) > 0 && N(PropertyType.PR_CLIPHEIGHT) > 0)
                    clip = Intersect(clip, new(position.X + N(PropertyType.PR_CLIPLEFT), position.Y + N(PropertyType.PR_CLIPTOP), N(PropertyType.PR_CLIPWIDTH), N(PropertyType.PR_CLIPHEIGHT)));
                int alpha = Math.Clamp(N(PropertyType.PR_ALPHA), 0, 511);
                float brightness = Math.Clamp(N(PropertyType.PR_BRIGHTNESS), 0, 255) / 255f;
                var width = N(PropertyType.PR_WIDTH); var height = N(PropertyType.PR_HEIGHT);
                var bounds = new RectF(position.X, position.Y, width, height);
                void Add(PresentationItem item) => items.Add(item with { Clip = Intersect(clip, item.Clip), Alpha = alpha, Brightness = brightness });
                void Sprite(string source, RectF? destination = null)
                {
                    var image = media.Image(source, N(PropertyType.PR_INDEX));
                    if (image is null) return;
                    var rect = destination ?? new(position.X, position.Y, (width > 0 ? width : image.Width) * zoom.X, (height > 0 ? height : image.Height) * zoom.Y);
                    if (destination is null) bounds = rect;
                    var sourceRect = new RectF(0, 0, N(PropertyType.PR_FLIPH) != 0 ? -image.Width : image.Width, N(PropertyType.PR_FLIPV) != 0 ? -image.Height : image.Height);
                    Add(new SpriteItem(image, rect, sourceRect));
                }
                void Hit(RectF rect, int index = -1, TextLayoutResult? layout = null, Vector2 textOrigin = default)
                {
                    if (updateHits && !obj.Get(PropertyType.PR_PAUSED).AsBool()) hits.Add(new(obj, rect, clip, index, layout, textOrigin));
                }
                string source = obj.Get(PropertyType.PR_SOURCE).AsString();
                bool hover = Hover?.Owner == obj;
                if (obj.Cinema is { } cinema)
                {
                    int first = items.Count;
                    AddCinema(items, cinema, cinema.Motion is null ? position : origin + plus, cinema.Motion is null ? clip : inheritedClip);
                    float cinemaBrightness = cinema.MotionState?.OwnedProperties.HasFlag(LiveMaker.Core.Cinema.MotionOwnedProperties.Brightness) == true ? 1 : brightness;
                    for (int i = first; i < items.Count; i++) items[i] = items[i] with { Brightness = items[i].Brightness * cinemaBrightness };
                }
                else switch (obj.Kind)
                {
                    case SceneObjectKind.Box:
                        if (source.Length > 0 && !source.StartsWith('$')) Sprite(source);
                        else Add(new SolidItem(bounds, source.StartsWith('$') ? SourceColor(source) : VmTextMeasurer.Color(N(PropertyType.PR_COLOR))));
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
                    case SceneObjectKind.Cinema: case SceneObjectKind.Movie:
                        if (source.StartsWith('$')) Add(new SolidItem(bounds, SourceColor(source)));
                        else
                        {
                            var alternate = hover ? obj.Get(Pressed ? PropertyType.PR_PRESSEDSOURCE : PropertyType.PR_HOVERSOURCE).AsString() : "";
                            Sprite(alternate.Length == 0 ? source : alternate);
                        }
                        break;
                    case SceneObjectKind.Message: case SceneObjectKind.Caption: case SceneObjectKind.CgCaption: case SceneObjectKind.Edit:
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
                        break;
                    case SceneObjectKind.Menu:
                        var style = text.Style(obj);
                        float mx = Math.Max(0, N(PropertyType.PR_MARGINX)), my = Math.Max(0, N(PropertyType.PR_MARGINY));
                        float y = position.Y + my;
                        var menuLayouts = obj.MenuItems.Select(m => new TextLayout(fonts).Layout([new TextRun(m.Name, style)], new(width > 0 ? Math.Max(1, width - 2 * mx) : vm.Width, OutputScale: text.OutputScale) { Wrap = width > 0 })).ToArray();
                        float actualWidth = width > 0 ? width : menuLayouts.Select(l => l.Lines.FirstOrDefault()?.Width ?? 0).DefaultIfEmpty(0).Max() + 2 * mx;
                        float actualHeight = height > 0 ? height : menuLayouts.Sum(l => l.Size.Y + my) + my;
                        bounds = bounds with { Width = actualWidth, Height = actualHeight };
                        DrawMenuFrame(obj, bounds, Add);
                        for (int i = 0; i < obj.MenuItems.Count; i++)
                        {
                            if (!obj.MenuItems[i].Visible) continue;
                            var line = menuLayouts[i];
                            var rect = new RectF(position.X, y, actualWidth, line.Size.Y + my);
                            if (hover && Hover?.MenuIndex == i) Add(new SolidItem(rect, VmTextMeasurer.Color(N(PropertyType.PR_HOVERCOLOR))));
                            Add(new TextItem(line, new(position.X + mx, y)) { Clip = bounds });
                            if (obj.MenuItems[i].Enabled) Hit(rect, i);
                            y += line.Size.Y + my;
                        }
                        break;
                    case SceneObjectKind.PreviewMenu:
                        var menu = media.Menu(source);
                        if (menu is null) break;
                        for (int i = 0; i < menu.Buttons.Count && i < obj.MenuItems.Count; i++)
                        {
                            var state = obj.MenuItems[i]; if (!state.Visible) continue;
                            var b = menu.Buttons[i];
                            if (obj.PreviewSelection is { } selection && selection.Index == i)
                            {
                                if (selection.Cinema is { } selectedCinema) AddCinema(items, selectedCinema, position, clip);
                                else if (media.Image(selection.Source, selection.FrameIndex) is { } selectedImage)
                                    Add(new SpriteItem(selectedImage, new(position.X + b.Left, position.Y + b.Top, selectedImage.Width, selectedImage.Height)));
                                continue;
                            }
                            string imageSource = !state.Enabled ? b.DisabledImage : hover && Hover?.MenuIndex == i ? (Pressed ? b.Get("DownImagePath") : b.HoverImage) : state.Checked ? b.SelectedImage : b.Source;
                            if (imageSource.Length == 0) imageSource = b.Source;
                            var image = media.Image(Relative(source, imageSource));
                            if (image is null) continue;
                            var rect = new RectF(position.X + b.Left, position.Y + b.Top, image.Width, image.Height);
                            Add(new SpriteItem(image, rect)); if (state.Enabled) Hit(rect, i);
                        }
                        break;
                }
                if (obj.Kind == SceneObjectKind.Button || obj.Get(PropertyType.PR_ONLBTNDOWN).AsString().Length > 0 && obj.TextPlayback is null) Hit(bounds);
                Visit(obj.Name, position, clip);
            }
        }
    }
    private Vector2 lastMouse;
    public SceneHit? HitTest(Vector2 point, int button = 0)
    {
        lastMouse = point;
        return hits.LastOrDefault(h => h.Contains(point) && h.Owner.Get(PropertyType.PR_IGNOREMOUSE).AsInt() != 1
            && !(button == 1 && h.Owner.Get(PropertyType.PR_IGNOREMOUSE).AsInt() is 2 or 3)
            && !(button == 2 && h.Owner.Get(PropertyType.PR_IGNOREMOUSE).AsInt() is 2 or 4));
    }
    public SceneHit? ConfirmTarget() => hits.FirstOrDefault(h => h.MenuIndex >= 0 && (h.Owner.Kind == SceneObjectKind.Menu || h.Owner.Get(PropertyType.PR_HANDLEKEY).AsBool()))
        ?? hits.LastOrDefault(h => h.Owner.TextPlayback is not null);
    public static RectF? Intersect(RectF? a, RectF? b)
    {
        if (a is null) return b; if (b is null) return a;
        float x = Math.Max(a.Value.X, b.Value.X), y = Math.Max(a.Value.Y, b.Value.Y);
        return new(x, y, Math.Max(0, Math.Min(a.Value.X + a.Value.Width, b.Value.X + b.Value.Width) - x), Math.Max(0, Math.Min(a.Value.Y + a.Value.Height, b.Value.Y + b.Value.Height) - y));
    }
    private static TextColor SourceColor(string source) => VmTextMeasurer.Color(int.Parse(source.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    private static string Relative(string owner, string resource)
    {
        if (resource.Length == 0) return "";
        var slash = owner.Replace('/', '\\').LastIndexOf('\\');
        return GamePath.Normalize((slash < 0 ? "" : owner[..(slash + 1)]) + resource);
    }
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
        for (int i = 0; i < 9; i++) if (parts[i] is { } part && ws[i % 3] > 0 && hs[i / 3] > 0) add(new SpriteItem(part, new(xs[i % 3], ys[i / 3], ws[i % 3], hs[i / 3])));
    }
}
