using System.Numerics;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player;

public sealed partial class ScenePresenter
{
    private void DrawPreviewMenu(SceneObject obj, string source, List<PresentationItem> items, Vector2 origin, RectF? clip, RectF? hitClip,
        Action<PresentationItem> add, bool updateHits)
    {
        if (obj.PreviewMenu is not { } menu) return;
        var selection = obj.PreviewSelection;
        for (int i = 0; i < menu.Buttons.Count && i < obj.MenuItems.Count; i++)
        {
            var state = obj.MenuItems[i]; if (!state.ImageVisible) continue;
            var b = menu.Buttons[i]; bool active = obj.Control.ActiveIndex == i;
            var settle = state.PlayingSettleImage && selection?.Index == i ? selection.Image : null;
            string path = settle?.Source ?? ControlVisual.Relative(source, ControlVisual.ItemSource(b, state, active));
            var cinema = settle?.Cinema ?? (state.Animation.Source == path ? state.Animation.Cinema : null);
            int frame = settle?.FrameAt(selection!.ElapsedMs) ?? state.Animation.Frame;
            if (cinema is not null) AddControlMotion(items, obj, cinema, origin, clip, hitClip, i, updateHits);
            else if (media.Image(path, frame) is { } image)
            {
                var rect = new RectF(origin.X + b.Left, origin.Y + b.Top, image.Width, image.Height);
                add(new SpriteItem(image, rect));
                if (updateHits && vm.IsInputAvailable(obj)) hits.Add(new(obj, rect, hitClip, i)
                { Mask = b.Number("CapMask") != 0 ? image : null, MaskLevel = Math.Clamp(b.Number("CapMaskLevel", 128), 1, 255) });
            }
            var preview = media.Image(ControlVisual.Relative(source, ControlVisual.PreviewSource(b, state, active)), state.Animation.Frame);
            if (preview is not null) add(new SpriteItem(preview, new(origin.X + b.PreviewLeft, origin.Y + b.PreviewTop, preview.Width, preview.Height)));
        }
        // SettlePrevPath is a second, foreground child, never the button's hit geometry.
        if (selection is { Complete: false, Overlay: { } overlay } && !overlay.Finished(selection.ElapsedMs))
        {
            var b = menu.Buttons[selection.Index];
            if (overlay.Cinema is { } motion) AddObjectCinema(items, obj, motion, origin, clip);
            else if (media.Image(overlay.Source, overlay.FrameAt(selection.ElapsedMs)) is { } image)
                add(new SpriteItem(image, new(origin.X + b.PreviewLeft, origin.Y + b.PreviewTop, image.Width, image.Height)));
        }
    }
}
