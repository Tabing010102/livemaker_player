using System.Globalization;
using System.Numerics;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player;

public sealed partial class ScenePresenter
{
    public (Vector2 Position, float Height)? EditCaret { get; private set; }
    private TextLayoutResult SingleLine(string value, TextStyle style)
    {
        var layout = new TextLayout(fonts).Layout([new TextRun(value, style)], new(float.MaxValue, OutputScale: text.OutputScale) { Wrap = false });
        return new(layout.Elements, layout.Lines, layout.Carets, layout.OutputScale, new(layout.Lines.Select(l => l.Width).DefaultIfEmpty(0).Max(), layout.Size.Y));
    }
    private static bool HasMouseEvents(SceneObject obj) => MouseEvents.Any(p => obj.Get(p).AsString().Length > 0);
    private static readonly PropertyType[] MouseEvents = [PropertyType.PR_ONMOUSEMOVE, PropertyType.PR_ONMOUSEIN, PropertyType.PR_ONMOUSEOUT,
        PropertyType.PR_ONLBTNDOWN, PropertyType.PR_ONLBTNUP, PropertyType.PR_ONRBTNDOWN, PropertyType.PR_ONRBTNUP, PropertyType.PR_ONWHEELDOWN, PropertyType.PR_ONWHEELUP];
    private static void DrawBox(SceneObject obj, RectF bounds, Action<PresentationItem> add)
    {
        string source = obj.Get(PropertyType.PR_SOURCE).AsString();
        int color = obj.Get(PropertyType.PR_COLOR).AsInt();
        if (source.StartsWith('$')) add(new SolidItem(bounds, SourceColor(source)));
        else if (color != -1) add(new SolidItem(bounds, VmTextMeasurer.Color(color)));
        float border = Math.Max(0, obj.Get(PropertyType.PR_BORDERWIDTH).AsInt());
        if (border <= 0) return;
        var shade = VmTextMeasurer.Color(obj.Get(PropertyType.PR_BORDERCOLOR).AsInt());
        add(new SolidItem(bounds with { Height = border }, shade));
        add(new SolidItem(bounds with { Y = bounds.Y + bounds.Height - border, Height = border }, shade));
        add(new SolidItem(bounds with { Width = border }, shade));
        add(new SolidItem(bounds with { X = bounds.X + bounds.Width - border, Width = border }, shade));
    }
    private static void TileImage(RgbaImage image, RectF bounds, int horizontal, int vertical, Action<PresentationItem> add)
    {
        if (image.Width <= 0 || image.Height <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return;
        float x0 = bounds.X + (horizontal == 1 ? (bounds.Width - image.Width) / 2 : horizontal == 2 ? bounds.Width - image.Width : 0);
        float y0 = bounds.Y + (vertical == 1 ? (bounds.Height - image.Height) / 2 : vertical == 2 ? bounds.Height - image.Height : 0);
        x0 -= MathF.Ceiling((x0 - bounds.X) / image.Width) * image.Width;
        y0 -= MathF.Ceiling((y0 - bounds.Y) / image.Height) * image.Height;
        int count = 0;
        for (float y = y0; y < bounds.Y + bounds.Height && count < 100000; y += image.Height)
            for (float x = x0; x < bounds.X + bounds.Width && count < 100000; x += image.Width, count++)
                add(new SpriteItem(image, new(x, y, image.Width, image.Height)) { Clip = bounds });
    }
    private RectF DrawMenu(SceneObject obj, RectF initial, RectF? clip, Action<PresentationItem> add, bool updateHits)
    {
        int N(PropertyType p) => obj.Get(p).AsInt();
        var style = text.Style(obj);
        float mx = Math.Max(0, N(PropertyType.PR_MARGINX)), my = Math.Max(0, N(PropertyType.PR_MARGINY));
        var check = media.StripImage(obj.Get(PropertyType.PR_CHECKSOURCE).AsString(), 2, 0);
        var scroll = media.StripImage(obj.Get(PropertyType.PR_SCROLLSOURCE).AsString(), 7, 0);
        int count = obj.MenuItems.Count, rows = N(PropertyType.PR_ROWCOUNT);
        var visible = Enumerable.Range(0, count).Where(i => obj.MenuItems[i].Visible).ToArray();
        rows = rows > 0 ? Math.Min(rows, visible.Length) : visible.Length;
        bool scrolling = rows < visible.Length;
        float checkWidth = check?.Width ?? 0, scrollWidth = scrolling ? scroll?.Width ?? 12 : 0;
        var layouts = obj.MenuItems.Select(m => new TextLayout(fonts).Layout([new TextRun(m.Name, style)],
            new(initial.Width > 0 ? Math.Max(1, initial.Width - 2 * mx - checkWidth - scrollWidth) : vm.Width, OutputScale: text.OutputScale) { Wrap = initial.Width > 0 })).ToArray();
        float rowHeight = layouts.Select(l => l.Size.Y).DefaultIfEmpty(fonts.EmptyRowHeight(style)).Max() + Math.Max(0, text.LineSpace(obj));
        var size = vm.GetControlSize(obj);
        var bounds = initial with { Width = size.Width, Height = size.Height };
        DrawBox(obj, bounds, add); DrawMenuFrame(obj, bounds, add);
        var border = vm.GetMenuInsets(obj);
        var inner = new RectF(bounds.X + border.Left, bounds.Y + border.Top, Math.Max(0, bounds.Width - border.Left - border.Right), Math.Max(0, bounds.Height - border.Top - border.Bottom));
        var content = Intersect(clip, inner);
        int top = Array.FindIndex(visible, i => i >= N(PropertyType.PR_TOPINDEX));
        top = Math.Clamp(top < 0 ? visible.Length : top, 0, Math.Max(0, visible.Length - rows));
        for (int row = 0; row < rows; row++)
        {
            int index = visible[top + row]; var state = obj.MenuItems[index];
            bool active = obj.Control.ActiveIndex == index;
            float y = inner.Y + my + row * rowHeight;
            var rect = new RectF(inner.X, y, inner.Width - scrollWidth, rowHeight);
            if (active && N(PropertyType.PR_HOVERCOLOR) != -1) add(new SolidItem(rect, VmTextMeasurer.Color(N(PropertyType.PR_HOVERCOLOR))) { Clip = content });
            var line = layouts[index];
            if (active)
            {
                int flags = N(PropertyType.PR_FONTHOVERSTYLE);
                var hoverStyle = style with { Color = VmTextMeasurer.Color(N(PropertyType.PR_FONTHOVERCOLOR)), Bold = (flags & 1) != 0, Italic = (flags & 2) != 0,
                    Underline = (flags & 4) != 0, Strikeout = (flags & 8) != 0, OutlineWidth = style.UserScale * Math.Max(0, N(PropertyType.PR_FONTHOVERBORDER)),
                    OutlineColor = VmTextMeasurer.Color(N(PropertyType.PR_FONTHOVERBORDERCOLOR)), ShadowOffset = new(style.UserScale * Math.Max(0, N(PropertyType.PR_FONTHOVERSHADOW))),
                    ShadowColor = VmTextMeasurer.Color(N(PropertyType.PR_FONTHOVERSHADOWCOLOR)) };
                line = new TextLayout(fonts).Layout([new TextRun(state.Name, hoverStyle)], new(Math.Max(1, rect.Width - mx * 2 - checkWidth), OutputScale: text.OutputScale));
            }
            float available = rect.Width - 2 * mx - checkWidth;
            float lineWidth = line.Lines.Select(l => l.Width).DefaultIfEmpty(0).Max();
            float x = inner.X + mx + checkWidth + (N(PropertyType.PR_HALIGN) == 1 ? (available - lineWidth) / 2 : N(PropertyType.PR_HALIGN) == 2 ? available - lineWidth : 0);
            add(new TextItem(line, new(x, y)) { Clip = content });
            if (state.Checked && media.StripImage(obj.Get(PropertyType.PR_CHECKSOURCE).AsString(), 2, active ? 1 : 0) is { } mark)
                add(new SpriteItem(mark, new(inner.X + mx, y + (rowHeight - mark.Height) / 2, mark.Width, mark.Height)) { Clip = content });
            if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, rect, content, index));
        }
        if (scrolling)
        {
            var area = new RectF(inner.X + inner.Width - scrollWidth, inner.Y + my, scrollWidth, Math.Max(0, inner.Height - 2 * my));
            DrawMenuScroll(obj, area, content, top, rows, visible.Length, add, updateHits);
        }
        return bounds;
    }
    private void DrawMenuScroll(SceneObject obj, RectF area, RectF? clip, int top, int rows, int count, Action<PresentationItem> add, bool updateHits)
    {
        string source = obj.Get(PropertyType.PR_SCROLLSOURCE).AsString();
        float end = Math.Min(area.Height / 2, media.StripImage(source, 7, 0)?.Height ?? 12);
        var track = area with { Y = area.Y + end, Height = Math.Max(0, area.Height - 2 * end) };
        float size = Math.Min(track.Height, Math.Max(8, track.Height * rows / Math.Max(1, count)));
        float y = track.Y + (track.Height - size) * top / Math.Max(1, count - rows);
        Draw(area with { Height = end }, ControlPart.Decrease, 0);
        Draw(area with { Y = area.Y + area.Height - end, Height = end }, ControlPart.Increase, 2);
        Draw(track, ControlPart.TrackBefore, 4);
        Draw(track with { Y = y, Height = size }, ControlPart.Thumb, 6);
        void Draw(RectF rect, ControlPart part, int frame)
        {
            if (part != ControlPart.Thumb && obj.Control.Pressed && obj.Control.PressedPart == part) frame++;
            if (media.StripImage(source, 7, frame) is { } image)
            {
                if (part == ControlPart.Thumb) add(new SpriteItem(image, rect));
                else TileImage(image, rect, 0, 0, add);
            }
            else add(new SolidItem(rect, part == ControlPart.Thumb ? new(180, 180, 180) : new TextColor(70, 70, 70)));
            if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, rect, clip) { Part = part, Track = track, ThumbLength = size });
        }
    }
    private void DrawNumeric(SceneObject obj, Vector2 position, RectF? clip, Action<PresentationItem> add, bool updateHits)
    {
        int N(PropertyType p) => obj.Get(p).AsInt();
        string source = obj.Get(PropertyType.PR_SOURCE).AsString();
        bool vertical = N(PropertyType.PR_ORIENTATION) == 1, gauge = obj.Kind == SceneObjectKind.Gauge;
        var bar = media.StripImage(source, 2, 0); var thumb = media.StripImage(obj.Get(PropertyType.PR_THUMBSOURCE).AsString(), 3, 0);
        var button = media.StripImage(obj.Get(PropertyType.PR_BUTTONSOURCE).AsString(), 6, 0);
        var controlSize = vm.GetControlSize(obj);
        float length = vertical ? controlSize.Height : controlSize.Width;
        float cross = vertical ? controlSize.Width : controlSize.Height;
        float end = gauge ? 0 : Math.Min(length / 2, vertical ? button?.Height ?? 0 : button?.Width ?? 0);
        RectF Rect(float axis, float span, float thickness = -1) => vertical
            ? new(position.X + (cross - (thickness < 0 ? cross : thickness)) / 2, position.Y + axis, thickness < 0 ? cross : thickness, span)
            : new(position.X + axis, position.Y + (cross - (thickness < 0 ? cross : thickness)) / 2, span, thickness < 0 ? cross : thickness);
        var track = Rect(end, Math.Max(0, length - 2 * end));
        float trackLength = vertical ? track.Height : track.Width;
        bool reversed = LmVm.ControlAxisReversed(obj);
        void Fill(RgbaImage? image, double fraction)
        {
            if (image is null || fraction <= 0) return;
            float size = trackLength * (float)fraction;
            var region = Rect(end + (reversed ? trackLength - size : 0), size, vertical ? image.Width : image.Height);
            TileImage(image, region, 0, 0, add);
        }
        if (gauge)
        {
            var state = obj.Control.Gauge;
            Fill(media.StripImage(source, 2, 1), LmVm.ControlFraction(obj, state.LossValue));
            Fill(bar, LmVm.ControlFraction(obj, state.DisplayValue));
            if (updateHits && vm.IsInputAvailable(obj) && HasMouseEvents(obj)) hits.Add(new(obj, track, clip));
            return;
        }
        if (bar is not null) TileImage(media.StripImage(source, 2, obj.Kind == SceneObjectKind.Scrollbar && obj.Control.Pressed && obj.Control.PressedPart is ControlPart.TrackBefore or ControlPart.TrackAfter ? 1 : 0)!, Rect(end, trackLength, vertical ? bar.Width : bar.Height), 0, 0, add);
        else add(new SolidItem(track, new(80, 80, 80)));
        if (obj.Kind == SceneObjectKind.Slider) Fill(media.StripImage(source, 2, 1), LmVm.ControlFraction(obj));
        float thumbSize = Math.Min(trackLength, vertical ? thumb?.Height ?? 12 : thumb?.Width ?? 12);
        float fraction = (float)LmVm.ControlFraction(obj); if (reversed) fraction = 1 - fraction;
        float offset = (trackLength - thumbSize) * fraction;
        Hit(track, ControlPart.TrackBefore);
        if (end > 0)
        {
            DrawEnd(Rect(0, end), ControlPart.Decrease, 0);
            DrawEnd(Rect(length - end, end), ControlPart.Increase, 3);
        }
        int thumbFrame = obj.Control.Held ? 2 : obj.Control.Hovered && obj.Control.HoverPart == ControlPart.Thumb ? 1 : 0;
        var thumbImage = media.StripImage(obj.Get(PropertyType.PR_THUMBSOURCE).AsString(), 3, thumbFrame);
        var thumbRect = Rect(end + offset, thumbSize, vertical ? thumbImage?.Width ?? cross : thumbImage?.Height ?? cross);
        if (thumbImage is not null) add(new SpriteItem(thumbImage, thumbRect));
        else add(new SolidItem(thumbRect, new(190, 190, 190)));
        Hit(thumbRect, ControlPart.Thumb, thumbImage);
        void Hit(RectF rect, ControlPart part, RgbaImage? mask = null)
        {
            if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, rect, clip)
            { Part = part, Track = track, ThumbLength = thumbSize, Mask = obj.Get(PropertyType.PR_CAPTUREMASK).AsBool() ? mask : null, MaskLevel = Math.Clamp(N(PropertyType.PR_CAPMASKLEVEL), 1, 255) });
        }
        void DrawEnd(RectF rect, ControlPart part, int frame)
        {
            frame += obj.Control.Pressed && obj.Control.PressedPart == part ? 2 : obj.Control.Hovered && obj.Control.HoverPart == part ? 1 : 0;
            if (media.StripImage(obj.Get(PropertyType.PR_BUTTONSOURCE).AsString(), 6, frame) is { } image) { add(new SpriteItem(image, rect)); Hit(rect, part, image); }
        }
    }
    private void DrawEdit(SceneObject obj, RectF bounds, RectF? clip, Action<PresentationItem> add, bool updateHits)
    {
        DrawBox(obj, bounds, add);
        var state = obj.Control.Edit; var style = text.Style(obj); string value = obj.Get(PropertyType.PR_TEXT).AsString();
        state.Select(value, state.Anchor, state.Caret);
        float Width(string s) => SingleLine(s, style).Size.X;
        float caret = Width(value[..state.Caret]);
        bool focused = vm.FocusedControl == obj;
        if (focused)
        {
            if (caret - state.ScrollX > bounds.Width - 4) state.ScrollX = Math.Max(0, caret - bounds.Width + 4);
            if (caret < state.ScrollX) state.ScrollX = caret;
        }
        float lineHeight = fonts.EmptyRowHeight(style);
        Vector2 origin = new(bounds.X + 2 - state.ScrollX, bounds.Y + Math.Max(0, (bounds.Height - lineHeight) / 2));
        var content = Intersect(clip, bounds);
        if (focused && state.SelectionLength > 0)
        {
            float start = Width(value[..state.SelectionStart]), finish = Width(value[..(state.SelectionStart + state.SelectionLength)]);
            add(new SolidItem(new(origin.X + start, origin.Y, finish - start, lineHeight), new(65, 100, 155)) { Clip = content });
        }
        string display = value.Insert(state.Caret, focused ? state.Composition : "");
        var layout = SingleLine(display, style);
        add(new TextItem(layout, origin) { Clip = content });
        if (focused)
        {
            float composing = Width(state.Composition[..Math.Clamp(state.CompositionCursor, 0, state.Composition.Length)]);
            if (state.Composition.Length > 0)
                add(new SolidItem(new(origin.X + caret, origin.Y + lineHeight, Width(state.Composition), 1), style.Color) { Clip = content });
            var position = new Vector2(origin.X + caret + composing, origin.Y);
            if (vm.Now % 1000 < 500) add(new SolidItem(new(position.X, position.Y, 1, lineHeight), style.Color) { Clip = content });
            if (updateHits) EditCaret = (position, lineHeight);
        }
        if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, bounds, clip, Text: SingleLine(value, style), TextOrigin: origin));
    }
    public static int EditIndexAt(SceneHit hit, Vector2 point)
    {
        point = hit.Unwarp(point);
        string value = hit.Owner.Get(PropertyType.PR_TEXT).AsString();
        var boundaries = StringInfo.ParseCombiningCharacters(value).Append(value.Length).ToArray();
        if (hit.Text is null) return value.Length;
        int closest = Enumerable.Range(0, hit.Text.Carets.Count).MinBy(i => Math.Abs(hit.Text.Carets[i].X - (point.X - hit.TextOrigin.X))
            + (hit.Owner.Kind == SceneObjectKind.Memo ? Math.Abs(hit.Text.Carets[i].Y - (point.Y - hit.TextOrigin.Y - hit.Owner.Get(PropertyType.PR_FONTHEIGHT).AsInt() / 2f)) * 1000 : 0));
        return boundaries[Math.Min(closest, boundaries.Length - 1)];
    }
}
