using System.Numerics;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Input;

/// <summary>Routes one snapshot through painter-order hits, pointer capture and the VM's focused controls.</summary>
public sealed partial class SceneInput(LmVm vm, ScenePresenter presenter)
{
    private SceneHit? previous, leftCapture, rightCapture;
    private Vector2 previousMouse;
    private Vector2? autoPointer;
    private float grabOffset;
    private long nextPointerRepeat;
    public Func<string>? ReadClipboard { get; set; }
    public Action<string>? WriteClipboard { get; set; }
    public SceneHit? Captured => leftCapture;

    internal PointerState CapturePointer() => new(previousMouse.X, previousMouse.Y, presenter.Pointer.X, presenter.Pointer.Y,
        Target(previous), Target(presenter.Hover));
    private static PointerTarget? Target(SceneHit? hit) => hit is null ? null : new(hit.Owner.Order, hit.MenuIndex, hit.Part);
    internal void RestorePointer(PointerState state)
    {
        previousMouse = new(state.X, state.Y); presenter.Pointer = new(state.HitX, state.HitY);
        previous = Find(state.Previous); presenter.Hover = Find(state.Hover);
        SceneHit? Find(PointerTarget? target)
        {
            if (target is null) return null;
            return presenter.Hits.FirstOrDefault(h => h.Owner.Order == target.Order && h.MenuIndex == target.Index && h.Part == target.Part) ??
                (vm.Scene.Objects.FirstOrDefault(o => o.Order == target.Order) is { } o ? new(o, default, null, target.Index) { Part = target.Part } : null);
        }
    }

    public void Apply(PlayerInput input, long? now = null)
    {
        long time = now ?? vm.Now;
        vm.Input.MouseX = (int)input.Mouse.X; vm.Input.MouseY = (int)input.Mouse.Y;
        vm.Input.KeysDown.Clear(); foreach (var key in input.DownKeys) vm.Input.KeysDown.Add(VirtualKey(key));
        foreach (var key in input.PressedKeys) vm.Input.KeysClicked.Add(VirtualKey(key));
        foreach (var key in input.ReleasedKeys) vm.Input.KeysReleased.Add(VirtualKey(key));
        if (leftCapture is { } captured && !vm.IsInputAvailable(captured.Owner)) { vm.ReleaseControl(captured.Owner, notify: false); leftCapture = null; }
        if (rightCapture is { } right && !vm.IsInputAvailable(right.Owner)) rightCapture = null;
        var hit = input.MouseInside ? presenter.HitTest(input.Mouse) : null;
        presenter.Hover = hit;
        if (hit?.Owner != previous?.Owner)
        {
            if (previous is not null)
            {
                vm.HoverControl(previous.Owner, -1, false);
                if (vm.IsInputAvailable(previous.Owner)) vm.QueueObjectEvent(previous.Owner, PropertyType.PR_ONMOUSEOUT);
            }
            if (hit is not null) vm.QueueObjectEvent(hit.Owner, PropertyType.PR_ONMOUSEIN);
        }
        if (hit is not null)
        {
            if (hit.Owner != previous?.Owner || hit.MenuIndex != previous?.MenuIndex || hit.Part != previous?.Part || input.Mouse != previousMouse)
                vm.HoverControl(hit.Owner, hit.MenuIndex, true, hit.Part);
            if (input.Mouse != previousMouse) vm.QueueObjectEvent(hit.Owner, PropertyType.PR_ONMOUSEMOVE);
        }
        if (input.LeftPressed && input.MouseInside)
        {
            vm.Input.LeftDown = true; vm.Input.LeftClick = true;
            if (presenter.HitTest(input.Mouse, 1) is { } down) BeginPress(down, input.Mouse, time);
        }
        if (leftCapture is { } drag && vm.Input.LeftDown)
        {
            if (drag.Part == ControlPart.Thumb) Drag(drag, input.Mouse);
            else if (drag.Track is null && drag.Owner.Kind is SceneObjectKind.Edit or SceneObjectKind.Memo && !input.LeftPressed)
            {
                var current = presenter.Hits.FirstOrDefault(h => h.Owner == drag.Owner) ?? drag;
                drag.Owner.Control.Edit.Select(drag.Owner.Get(PropertyType.PR_TEXT).AsString(), drag.Owner.Control.Edit.Anchor, ScenePresenter.EditIndexAt(current, input.Mouse));
            }
            else if (drag.Part != ControlPart.Body && time >= nextPointerRepeat)
            { Step(drag, input.Mouse); nextPointerRepeat = time + Math.Max(1, vm.Input.RepeatIntervalMs); }
        }
        if (input.LeftReleased) EndPress(input.Mouse, input.MouseInside);
        if (input.RightPressed && input.MouseInside)
        {
            vm.Input.RightDown = true;
            bool cancelled = vm.CancelMenuOnRightPress();
            rightCapture = cancelled ? null : presenter.HitTest(input.Mouse, 2);
            vm.Input.RightClick = !cancelled && rightCapture is null;
            if (rightCapture is { } down)
                PointerEvent(down.Owner, PropertyType.PR_ONRBTNDOWN, input.Mouse);
        }
        if (input.RightReleased)
        {
            vm.Input.RightDown = false;
            if (rightCapture is { } up && vm.Scene.Find(up.Owner.Name) == up.Owner) PointerEvent(up.Owner, PropertyType.PR_ONRBTNUP, input.Mouse);
            rightCapture = null;
        }
        if (input.Wheel != 0 && input.MouseInside)
        {
            int key = input.Wheel > 0 ? 257 : 256; vm.Input.KeysClicked.Add(key); vm.Input.KeysRepeated.Add(key);
            if (hit is not null)
            {
                vm.QueueObjectEvent(hit.Owner, input.Wheel > 0 ? PropertyType.PR_ONWHEELUP : PropertyType.PR_ONWHEELDOWN);
                if (hit.Owner.Kind == SceneObjectKind.Menu) ScrollMenu(hit.Owner, input.Wheel > 0 ? -1 : 1);
                if (hit.Owner.Kind == SceneObjectKind.Memo) ScrollMemo(hit, -input.Wheel * Math.Abs(hit.Owner.Get(PropertyType.PR_FONTHEIGHT).AsInt()) * 3);
            }
        }
        if (vm.FocusedControl is { Kind: SceneObjectKind.Edit or SceneObjectKind.Memo } edit)
        {
            bool control = vm.Input.KeysDown.Contains(17);
            if (control && vm.Input.KeysClicked.Overlaps([67, 88]))
            {
                WriteClipboard?.Invoke(edit.Control.Edit.SelectedText(edit.Get(PropertyType.PR_TEXT).AsString()));
                if (vm.Input.KeysClicked.Contains(88)) vm.CommitEditText("");
            }
            if (control && vm.Input.KeysClicked.Contains(86)) vm.CommitEditText(ReadClipboard?.Invoke() ?? "");
            else if (!control && input.Text.Length != 0) vm.CommitEditText(input.Text);
            vm.SetEditComposition(input.Composition, input.CompositionCursor);
        }
        presenter.Pressed = vm.Input.LeftDown;
        previous = hit; previousMouse = input.Mouse;
    }
    private void BeginPress(SceneHit hit, Vector2 point, long now)
    {
        leftCapture = hit; vm.PressControl(hit.Owner, hit.MenuIndex, hit.Part);
        if (hit.Owner.Kind == SceneObjectKind.PreviewMenu)
        {
            // The native control consumes @LClick (+D5h) even without an OnLBtnDown handler.
            // Otherwise the concurrent Mes idle handler advances the page and disables the toolbar before release.
            vm.Input.LeftClick = false;
            vm.PressPreviewItem(hit.Owner, hit.MenuIndex);
        }
        PointerEvent(hit.Owner, PropertyType.PR_ONLBTNDOWN, point);
        nextPointerRepeat = now + Math.Max(1, vm.Input.RepeatDelayMs);
        if (hit.Part == ControlPart.Thumb)
            grabOffset = Axis(hit, point) - (Vertical(hit.Owner) ? hit.Bounds.Y : hit.Bounds.X);
        else if (hit.MenuIndex >= 0) { if (hit.Owner.Kind != SceneObjectKind.PreviewMenu) vm.ActivateMenuItem(hit.Owner.Name, hit.MenuIndex); }
        else if (hit.Track is not null) Step(hit, point);
        else if (hit.Owner.Kind is SceneObjectKind.Edit or SceneObjectKind.Memo)
        {
            int caret = ScenePresenter.EditIndexAt(hit, point);
            hit.Owner.Control.Edit.Select(hit.Owner.Get(PropertyType.PR_TEXT).AsString(), vm.Input.KeysDown.Contains(16) ? hit.Owner.Control.Edit.Anchor : caret, caret);
        }
        else if (hit.Owner.TextPlayback is not null || hit.Text?.HitTestLink(point - hit.TextOrigin) is { Length: > 0 }) Activate(hit, point);
    }
    private void EndPress(Vector2 point, bool inside)
    {
        vm.Input.LeftDown = false;
        if (leftCapture is { } captured)
        {
            vm.ReleaseControl(captured.Owner);
            if (vm.Scene.Find(captured.Owner.Name) == captured.Owner)
            {
                var hit = inside ? presenter.HitTest(point, 1) : null;
                if (hit?.Owner == captured.Owner && hit.MenuIndex == captured.MenuIndex && vm.IsInputAvailable(captured.Owner))
                {
                    if (captured.Owner.Kind == SceneObjectKind.Button) vm.ActivateButton(captured.Owner);
                    if (captured.Owner.Kind == SceneObjectKind.PreviewMenu && captured.MenuIndex >= 0) vm.ActivateMenuItem(captured.Owner.Name, captured.MenuIndex);
                }
                PointerEvent(captured.Owner, PropertyType.PR_ONLBTNUP, point);
            }
        }
        leftCapture = null;
    }
    private void PointerEvent(SceneObject owner, PropertyType kind, Vector2 point)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        vm.QueueObjectEvent(owner, kind, presenter.TryGetInputOrigin(owner, out var origin)
            ? [((int)point.X - (int)origin.X).ToString(culture), ((int)point.Y - (int)origin.Y).ToString(culture)] : null);
    }
    public void Activate(SceneHit hit, Vector2 mouse)
    {
        if (!vm.IsInputAvailable(hit.Owner)) return;
        if (hit.Text?.HitTestLink(mouse - hit.TextOrigin, hit.Owner.TextPlayback is { } playback ? hit.Text.VisibleCount(playback.GlyphIndex) : int.MaxValue) is { Length: > 0 } link)
            vm.QueueObjectEvent(hit.Owner, PropertyType.PR_ONLINK, EventGlyph.SplitParameters(link));
        else if (hit.MenuIndex >= 0) vm.ActivateMenuItem(hit.Owner.Name, hit.MenuIndex);
        else if (hit.Owner.Kind == SceneObjectKind.Button) vm.ActivateButton(hit.Owner);
        else if (hit.Owner.TextPlayback is not null) vm.AdvanceText(hit.Owner);
        else vm.QueueObjectEvent(hit.Owner, PropertyType.PR_ONLBTNDOWN);
    }
    public void AutoClick()
    {
        if (vm.Input.LeftDown) { EndPress(autoPointer ?? new(vm.Input.MouseX, vm.Input.MouseY), true); autoPointer = null; return; }
        var target = presenter.ConfirmTarget();
        if (target is null) return;
        var point = new Vector2(target.Bounds.X + target.Bounds.Width / 2, target.Bounds.Y + target.Bounds.Height / 2);
        autoPointer = point;
        vm.Input.MouseX = (int)point.X; vm.Input.MouseY = (int)point.Y;
        vm.Input.LeftDown = true; vm.Input.LeftClick = true;
        var hit = presenter.HitTest(point, 1);
        if (hit is null) return;
        presenter.Hover = hit; vm.HoverControl(hit.Owner, hit.MenuIndex, true, hit.Part);
        BeginPress(hit, point, vm.Now);
    }
    private static bool Vertical(SceneObject item) => item.Kind is SceneObjectKind.Menu or SceneObjectKind.Memo || item.Get(PropertyType.PR_ORIENTATION).AsInt() == 1;
    private static float Axis(SceneHit hit, Vector2 point) => Vertical(hit.Owner) ? point.Y : point.X;
    private void Drag(SceneHit hit, Vector2 point)
    {
        if (hit.Track is not { } track) return;
        bool vertical = Vertical(hit.Owner);
        float travel = (vertical ? track.Height : track.Width) - hit.ThumbLength;
        double fraction = travel <= 0 ? 0 : Math.Clamp((Axis(hit, point) - (vertical ? track.Y : track.X) - grabOffset) / travel, 0, 1);
        if (hit.Owner.Kind == SceneObjectKind.Memo) { hit.Owner.Control.Edit.ScrollY = (float)fraction * hit.MaxScroll; return; }
        SetFraction(hit.Owner, fraction);
    }
    private void SetFraction(SceneObject item, double fraction)
    {
        if (item.Kind == SceneObjectKind.Menu)
        {
            int max = Math.Max(0, item.MenuItems.Count - Math.Max(1, item.Get(PropertyType.PR_ROWCOUNT).AsInt()));
            vm.SetProperty(item.Name, PropertyType.PR_TOPINDEX, (int)Math.Round(fraction * max)); return;
        }
        if (LmVm.ControlAxisReversed(item)) fraction = 1 - fraction;
        double min = item.Get(PropertyType.PR_MIN).AsInt(), maxValue = Math.Max(min, item.Get(PropertyType.PR_MAX).AsInt());
        vm.ChangeControlValue(item, (int)Math.Round(min + fraction * (maxValue - min), MidpointRounding.AwayFromZero));
    }
    private void Step(SceneHit hit, Vector2 point)
    {
        var item = hit.Owner;
        if (hit.Track is not { } track) return;
        bool vertical = Vertical(item);
        double current = item.Kind == SceneObjectKind.Memo ? item.Control.Edit.ScrollY / Math.Max(1, hit.MaxScroll) : item.Kind == SceneObjectKind.Menu ? item.Get(PropertyType.PR_TOPINDEX).AsFloat() / Math.Max(1, item.MenuItems.Count - item.Get(PropertyType.PR_ROWCOUNT).AsInt()) : LmVm.ControlFraction(item);
        bool reversed = item.Kind != SceneObjectKind.Menu && LmVm.ControlAxisReversed(item);
        if (reversed) current = 1 - current;
        float start = vertical ? track.Y : track.X, length = vertical ? track.Height : track.Width;
        int sign = hit.Part == ControlPart.Decrease ? -1 : hit.Part == ControlPart.Increase ? 1 : Axis(hit, point) < start + (length - hit.ThumbLength) * current + hit.ThumbLength / 2 ? -1 : 1;
        bool end = hit.Part is ControlPart.Decrease or ControlPart.Increase;
        if (item.Kind == SceneObjectKind.Memo) { ScrollMemo(hit, sign * (end ? Math.Abs(item.Get(PropertyType.PR_FONTHEIGHT).AsInt()) : item.Get(PropertyType.PR_HEIGHT).AsInt())); return; }
        if (item.Kind == SceneObjectKind.Menu) { ScrollMenu(item, sign * (end ? 1 : Math.Max(1, item.Get(PropertyType.PR_ROWCOUNT).AsInt()))); return; }
        if (item.Kind == SceneObjectKind.Slider && !end)
        {
            SetFraction(item, length <= hit.ThumbLength ? 0 : Math.Clamp((Axis(hit, point) - start - hit.ThumbLength / 2) / (length - hit.ThumbLength), 0, 1)); return;
        }
        int change = item.Get(end ? PropertyType.PR_SMALLCHANGE : PropertyType.PR_LARGECHANGE).AsInt();
        if (reversed) sign = -sign;
        vm.ChangeControlValue(item, (int)Math.Clamp(item.Get(PropertyType.PR_VALUE).AsInt() + sign * (long)change, int.MinValue, int.MaxValue));
    }
    private static void ScrollMemo(SceneHit hit, float delta) => hit.Owner.Control.Edit.ScrollY = Math.Clamp(hit.Owner.Control.Edit.ScrollY + delta, 0, hit.MaxScroll);
    private void ScrollMenu(SceneObject menu, int delta) => vm.SetProperty(menu.Name, PropertyType.PR_TOPINDEX,
        Math.Clamp(menu.Get(PropertyType.PR_TOPINDEX).AsInt() + delta, 0, Math.Max(0, menu.MenuItems.Count - Math.Max(1, menu.Get(PropertyType.PR_ROWCOUNT).AsInt()))));
    public static int VirtualKey(int key) => key switch
    {
        256 => 27, 257 or 335 => 13, 258 => 9, 259 => 8, 260 => 45, 261 => 46,
        262 => 39, 263 => 37, 264 => 40, 265 => 38, 266 => 33, 267 => 34, 268 => 36, 269 => 35,
        >= 290 and <= 301 => key - 290 + 112, 340 or 344 => 16, 341 or 345 => 17, 342 or 346 => 18, _ => key
    };
}

internal sealed record PointerTarget(long Order, int Index, ControlPart Part);
internal sealed record PointerState(float X, float Y, float HitX, float HitY, PointerTarget? Previous, PointerTarget? Hover);
