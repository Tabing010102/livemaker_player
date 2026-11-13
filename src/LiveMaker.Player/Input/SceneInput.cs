using System.Globalization;
using System.Numerics;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Input;

public sealed class SceneInput(LmVm vm, ScenePresenter presenter)
{
    private SceneHit? previous;
    public void Apply(PlayerInput input)
    {
        vm.Input.MouseX = (int)input.Mouse.X; vm.Input.MouseY = (int)input.Mouse.Y;
        if (input.LeftPressed && input.MouseInside) vm.Input.LeftDown = true;
        if (input.LeftReleased) vm.Input.LeftDown = false;
        vm.Input.LeftClick = input.LeftPressed && input.MouseInside; vm.Input.RightClick = input.RightPressed && input.MouseInside;
        vm.Input.RightDown = input.RightDown && input.MouseInside;
        vm.Input.KeysDown.Clear(); foreach (var key in input.DownKeys) vm.Input.KeysDown.Add(VirtualKey(key));
        foreach (var key in input.PressedKeys) { vm.Input.KeysClicked.Add(VirtualKey(key)); vm.Input.KeysRepeated.Add(VirtualKey(key)); }
        var hit = input.MouseInside ? presenter.HitTest(input.Mouse) : null;
        presenter.Hover = hit; presenter.Pressed = vm.Input.LeftDown;
        if (hit?.Owner != previous?.Owner)
        {
            if (previous is not null) vm.QueueObjectEvent(previous.Owner, PropertyType.PR_ONMOUSEOUT);
            if (hit is not null) vm.QueueObjectEvent(hit.Owner, PropertyType.PR_ONMOUSEIN);
        }
        if (hit is not null)
        {
            vm.QueueObjectEvent(hit.Owner, PropertyType.PR_ONMOUSEMOVE);
            if (input.LeftPressed && presenter.HitTest(input.Mouse, 1) is { } left) Activate(left, input.Mouse);
            if (input.LeftReleased && presenter.HitTest(input.Mouse, 1) is { } leftUp) vm.QueueObjectEvent(leftUp.Owner, PropertyType.PR_ONLBTNUP);
            if (input.RightPressed && presenter.HitTest(input.Mouse, 2) is { } right) vm.QueueObjectEvent(right.Owner, PropertyType.PR_ONRBTNDOWN);
            if (input.RightReleased && presenter.HitTest(input.Mouse, 2) is { } rightUp) vm.QueueObjectEvent(rightUp.Owner, PropertyType.PR_ONRBTNUP);
            if (input.Wheel != 0) vm.QueueObjectEvent(hit.Owner, input.Wheel > 0 ? PropertyType.PR_ONWHEELUP : PropertyType.PR_ONWHEELDOWN);
        }
        if (!input.LeftPressed && input.PressedKeys.Any(k => VirtualKey(k) is 13 or 32) && (hit is { MenuIndex: >= 0 } ? hit : presenter.ConfirmTarget()) is { } confirm) Activate(confirm, input.Mouse);
        foreach (var obj in vm.Scene.Objects.Where(o => o.Get(PropertyType.PR_HANDLEKEY).AsBool()))
            foreach (var key in input.ReleasedKeys) vm.QueueObjectEvent(obj, PropertyType.PR_ONKEYUP, [VirtualKey(key).ToString(CultureInfo.InvariantCulture)]);
        previous = hit;
    }
    public void Activate(SceneHit hit, Vector2 mouse)
    {
        if (hit.Text?.HitTestLink(mouse - hit.TextOrigin, hit.Owner.TextPlayback is { } playback ? hit.Text.VisibleCount(playback.GlyphIndex) : int.MaxValue) is { Length: > 0 } link)
            vm.QueueObjectEvent(hit.Owner, PropertyType.PR_ONLINK, EventGlyph.SplitParameters(link));
        else if (hit.MenuIndex >= 0)
            vm.SelectMenu(hit.Owner.Name, hit.Owner.MenuItems.Take(hit.MenuIndex).Count(m => m.Enabled && m.Visible));
        else if (hit.Owner.TextPlayback is not null) vm.AdvanceText(hit.Owner);
        else vm.QueueObjectEvent(hit.Owner, PropertyType.PR_ONLBTNDOWN);
    }
    public void AutoClick()
    {
        if (vm.Input.LeftDown) { vm.Input.LeftDown = false; return; }
        var target = presenter.ConfirmTarget();
        vm.Input.LeftDown = true; vm.Input.LeftClick = true; vm.Input.KeysClicked.Add(13); vm.Input.KeysRepeated.Add(13);
        if (target is null) return;
        var point = new Vector2(target.Bounds.X + target.Bounds.Width / 2, target.Bounds.Y + target.Bounds.Height / 2);
        vm.Input.MouseX = (int)point.X; vm.Input.MouseY = (int)point.Y;
        presenter.Hover = presenter.HitTest(point);
        if (presenter.HitTest(point, 1) is { } hit) Activate(hit, point);
    }
    public static int VirtualKey(int key) => key switch
    {
        256 => 27, 257 or 335 => 13, 258 => 9, 259 => 8, 260 => 45, 261 => 46,
        262 => 39, 263 => 37, 264 => 40, 265 => 38, 266 => 33, 267 => 34, 268 => 36, 269 => 35,
        >= 290 and <= 301 => key - 290 + 112, 340 or 344 => 16, 341 or 345 => 17, 342 or 346 => 18, _ => key
    };
}
