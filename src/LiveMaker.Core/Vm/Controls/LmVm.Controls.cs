using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private SceneObject? focusedControl;
    private readonly Dictionary<string, int[]> controlFrameDurations = new(StringComparer.OrdinalIgnoreCase);
    public SceneObject? FocusedControl => focusedControl is { } item && IsInputAvailable(item) ? item : null;

    public bool IsInputAvailable(SceneObject item)
    {
        if (Scene.Find(item.Name) != item || !Scene.InPrimary(item)) return false;
        for (SceneObject? current = item; current is not null; current = Scene.Find(current.Parent))
            if (!current.Get(PropertyType.PR_VISIBLE).AsBool() || current.Get(PropertyType.PR_PAUSED).AsBool() || current.Kind == SceneObjectKind.Cabinet || IsMenuAwaitingOpening(current)) return false;
        return item.Control.Phase is not (MenuPhase.Closing or MenuPhase.Closed);
    }
    public bool FocusControl(string name)
    {
        var next = Scene.Find(name);
        if (next is not null && (!IsInputAvailable(next) || !next.Get(PropertyType.PR_HANDLEKEY).AsBool())) return false;
        if (next == focusedControl) return true;
        if (focusedControl is { } old)
        {
            old.Control.Edit.Composition = "";
            if (Scene.Find(old.Name) == old && !Scene.InCabinet(old)) QueueObjectEvent(old, PropertyType.PR_ONFOCUSOUT);
        }
        focusedControl = next;
        if (next is not null) QueueObjectEvent(next, PropertyType.PR_ONFOCUSIN);
        return true;
    }
    public void HoverControl(SceneObject item, int index, bool inside, ControlPart part = ControlPart.Body)
    {
        if (Scene.Find(item.Name) != item) return;
        if (!IsInputAvailable(item)) { item.Control.Hovered = false; return; }
        if (item.Kind == SceneObjectKind.Button && item.Control.Hovered != inside && !item.Control.Clicked) item.Control.Animation.Restart(Now);
        item.Control.Hovered = inside; item.Control.HoverPart = part;
        if (item.Kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu or SceneObjectKind.MapImage)
            if (item.PreviewSelection is not { Complete: false }) SetActiveMenuItem(item, inside ? index : -1);
    }
    public void SetActiveMenuItem(SceneObject menu, int index)
    {
        if (index < -1 || index >= menu.MenuItems.Count || index >= 0 && !menu.MenuItems[index].ImageVisible) return;
        int previous = menu.Control.ActiveIndex;
        if (previous == index) return;
        if ((uint)previous < menu.MenuItems.Count)
        {
            var old = menu.MenuItems[previous]; old.Leaving = true; old.Settled = false; old.ImagePhase = PreviewImagePhase.Leave;
            QueueObjectEvent(menu, PropertyType.PR_ONMAPOUT, ItemParameters(menu, previous));
        }
        menu.Control.ActiveIndex = index;
        if (index >= 0)
        {
            var next = menu.MenuItems[index]; next.Leaving = false; next.Settled = false; next.ImagePhase = PreviewImagePhase.Enter;
            QueueObjectEvent(menu, PropertyType.PR_ONMAPIN, ItemParameters(menu, index));
        }
    }
    private static string[] ItemParameters(SceneObject menu, int index) => [menu.MenuItems[index].Name, index.ToString(CultureInfo.InvariantCulture)];

    /// <summary>Activates an original, unfiltered item index. Visibility changes never renumber items.</summary>
    public bool ActivateMenuItem(string name, int index)
    {
        if (Scene.Find(name) is not { } menu || !IsInputAvailable(menu) || (uint)index >= menu.MenuItems.Count) return false;
        var selected = menu.MenuItems[index];
        if (menu.PreviewSelection is { Complete: false }) return false;
        if (!selected.Enabled || !selected.ImageVisible) return false;
        SetActiveMenuItem(menu, index);
        if (menu.Kind == SceneObjectKind.PreviewMenu && selected.Group != 0)
        {
            if (selected.Selected && selected.Group > 0) return false;
            SetMenuSelected(menu, selected, selected.Group < 0 ? !selected.Selected : true);
        }
        selected.Settled = true;
        systemValues["@SelIndex"] = index; systemValues["@SelStr"] = selected.Name;
        Diagnostics.Emit(new(Now, "choice", selected.Name, Location, name));
        QueueObjectEvent(menu, PropertyType.PR_ONSELECT, ItemParameters(menu, index));
        if (menu.Kind == SceneObjectKind.MapImage && menu.Get(PropertyType.PR_AUTOSCRAP).AsBool()) { Scene.Delete(name); return true; }
        if (menu.Kind == SceneObjectKind.PreviewMenu) StartPreviewSelection(menu, index);
        else if (menu.Get(PropertyType.PR_AUTOSCRAP).AsBool()) CloseMenu(name);
        return true;
    }
    private static void SetMenuSelected(SceneObject menu, MenuItem selected, bool value)
    {
        if (menu.Kind == SceneObjectKind.PreviewMenu && selected.Group == 0) return;
        if (value && selected.Group > 0)
            foreach (var other in menu.MenuItems.Where(i => i.Group == selected.Group && i.Selected))
            { other.Selected = false; other.ImagePhase = PreviewImagePhase.GroupChange; }
        selected.Selected = value; selected.ImagePhase = PreviewImagePhase.GroupChange;
    }
    public bool ActivateButton(SceneObject button)
    {
        if (button.Kind != SceneObjectKind.Button || !IsInputAvailable(button)) return false;
        if (button.Get(PropertyType.PR_GROUPINDEX).AsInt() != 0)
        {
            bool value = !button.Get(PropertyType.PR_SELECTED).AsBool() || !button.Get(PropertyType.PR_ALLOWALLUP).AsBool();
            SetProperty(button.Name, PropertyType.PR_SELECTED, value);
        }
        button.Control.Clicked = true; button.Control.Animation.Restart(Now); button.Control.Animation.CompletionPending = true;
        QueueObjectEvent(button, PropertyType.PR_ONNOTIFY);
        if (button.Get(PropertyType.PR_AUTOSCRAP).AsBool() && button.Get(PropertyType.PR_GROUPINDEX).AsInt() == 0) Scene.Delete(button.Name);
        return true;
    }
    public void PressControl(SceneObject item, int index = -1, ControlPart part = ControlPart.Body)
    {
        if (item.Kind == SceneObjectKind.Button && !item.Control.Clicked) item.Control.Animation.Restart(Now);
        item.Control.Pressed = true; item.Control.PressedIndex = index; item.Control.PressedPart = part;
        FocusControl(item.Name);
        if (part == ControlPart.Thumb && item.Kind is SceneObjectKind.Slider or SceneObjectKind.Scrollbar)
        { item.Control.Held = true; QueueObjectEvent(item, PropertyType.PR_ONHOLD); }
    }
    public void ReleaseControl(SceneObject item, bool notify = true)
    {
        if (item.Kind == SceneObjectKind.Button && !item.Control.Clicked) item.Control.Animation.Restart(Now);
        item.Control.Pressed = false; item.Control.PressedIndex = -1;
        if (item.Control.Held) { item.Control.Held = false; if (notify) QueueObjectEvent(item, PropertyType.PR_ONRELEASE); }
    }
    public bool ChangeControlValue(SceneObject item, int value)
    {
        if (item.Kind is not (SceneObjectKind.Slider or SceneObjectKind.Scrollbar) || !IsInputAvailable(item)) return false;
        value = ClampControlValue(item, value);
        if (value == item.Get(PropertyType.PR_VALUE).AsInt()) return false;
        SetProperty(item.Name, PropertyType.PR_VALUE, value);
        QueueObjectEvent(item, PropertyType.PR_ONNOTIFY, [value.ToString(CultureInfo.InvariantCulture)]);
        return true;
    }
    public static int ClampControlValue(SceneObject item, int value) => Math.Clamp(value, item.Get(PropertyType.PR_MIN).AsInt(), Math.Max(item.Get(PropertyType.PR_MIN).AsInt(), item.Get(PropertyType.PR_MAX).AsInt()));
    public static double ControlFraction(SceneObject item, double? value = null)
    {
        double min = item.Get(PropertyType.PR_MIN).AsInt(), max = item.Get(PropertyType.PR_MAX).AsInt();
        return max <= min ? 0 : Math.Clamp(((value ?? item.Get(PropertyType.PR_VALUE).AsInt()) - min) / (max - min), 0, 1);
    }
    public static bool ControlAxisReversed(SceneObject item) => (item.Kind is SceneObjectKind.Slider or SceneObjectKind.Gauge && item.Get(PropertyType.PR_ORIENTATION).AsInt() == 1) ^ item.Get(PropertyType.PR_REVERSE).AsBool();
    public void CommitEditText(string value)
    {
        if (FocusedControl is not { Kind: SceneObjectKind.Edit or SceneObjectKind.Memo } edit || edit.Get(PropertyType.PR_READONLY).AsBool()) return;
        edit.Set(PropertyType.PR_TEXT, edit.Control.Edit.Insert(edit.Get(PropertyType.PR_TEXT).AsString(), value, edit.Kind == SceneObjectKind.Memo));
    }
    public void SetEditComposition(string value, int cursor)
    {
        if (FocusedControl is not { Kind: SceneObjectKind.Edit or SceneObjectKind.Memo } edit) return;
        edit.Control.Edit.Composition = edit.Get(PropertyType.PR_READONLY).AsBool() ? "" : value;
        edit.Control.Edit.CompositionCursor = Math.Clamp(cursor, 0, value.Length);
    }
    public void CancelMenu(SceneObject menu)
    {
        if (!menu.Get(PropertyType.PR_RCLICKSCRAP).AsBool()) return;
        systemValues["@SelIndex"] = -1; systemValues["@SelStr"] = "";
        if (menu.Kind == SceneObjectKind.MapImage) Scene.Delete(menu.Name); else CloseMenu(menu.Name);
    }
    /// <summary>The native surface tries registered menus newest first, before pointer hit testing.</summary>
    public bool CancelMenuOnRightPress()
    {
        var menu = Scene.Objects.Where(o => o.Kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu or SceneObjectKind.MapImage
            && o.Get(PropertyType.PR_RCLICKSCRAP).AsBool() && o.Get(PropertyType.PR_IGNOREMOUSE).AsInt() is 0 or 3
            && o.Get(PropertyType.PR_VISIBLE).AsBool() && !o.Get(PropertyType.PR_PAUSED).AsBool() && Scene.InPrimary(o) && !Scene.InCabinet(o)
            && o.Control.Phase is not (MenuPhase.Closing or MenuPhase.Closed) && !IsMenuAwaitingOpening(o)).MaxBy(o => o.Order);
        if (menu is null) return false;
        CancelMenu(menu); return true;
    }

    /// <summary>Opening scripts can query the real dimensions while the control is still off screen.</summary>
    public bool IsMenuAwaitingOpening(SceneObject item)
    {
        if (item.Control.Phase == MenuPhase.Opening)
        {
            foreach (var evt in events)
                if (evt.Kind == PropertyType.PR_ONOPENING && evt.Sender == item.Name) return true;
            foreach (var frame in frames)
                if (frame.PreparingMenu == item) return true;
        }
        return false;
    }
    private void FinishMenuPreparation(Frame frame)
    {
        if (frame.PreparingMenu is not { } menu) return;
        frame.PreparingMenu = null;
        if (Scene.Find(menu.Name) != menu || menu.Control.Phase != MenuPhase.Opening) return;
        menu.Control.PhaseUntil = Now + Math.Max(0, menu.Get(PropertyType.PR_DELAY).AsInt());
        if (menu.Control.PhaseUntil == Now) { menu.Control.Phase = MenuPhase.Open; QueueObjectEvent(menu, PropertyType.PR_ONOPENED); }
    }
    private void UpdateControlInput()
    {
        Input.UpdateRepeat(Now);
        if (focusedControl is not null && (!IsInputAvailable(focusedControl) || !focusedControl.Get(PropertyType.PR_HANDLEKEY).AsBool())) FocusControl("");
        bool tab = Input.KeysClicked.Contains(9);
        if (focusedControl is null || tab)
        {
            // Only Tab needs every candidate. Automatic focus prefers the last text/menu control.
            List<SceneObject>? candidates = tab ? [] : null;
            SceneObject? last = null, preferred = null;
            foreach (var candidate in Scene.DrawOrder())
            {
                if (!candidate.Get(PropertyType.PR_HANDLEKEY).AsBool() || !IsInputAvailable(candidate)) continue;
                candidates?.Add(candidate);
                last = candidate;
                if (candidate.Kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu or SceneObjectKind.Edit or SceneObjectKind.Memo)
                    preferred = candidate;
            }
            if (focusedControl is null && (preferred ?? last) is { } target) FocusControl(target.Name);
            if (candidates is { Count: > 0 } && focusedControl is not null)
            {
                int index = candidates.IndexOf(focusedControl);
                FocusControl(candidates[(index + (Input.KeysDown.Contains(16) ? candidates.Count - 1 : 1)) % candidates.Count].Name);
            }
        }
        if (FocusedControl is not { } item) return;
        if (Input.KeysClicked.Count > 0) QueueObjectEvent(item, PropertyType.PR_ONKEYDOWN, KeyParameters(Input.KeysClicked));
        if (Input.KeysReleased.Count > 0) QueueObjectEvent(item, PropertyType.PR_ONKEYUP, KeyParameters(Input.KeysReleased));
        if (Input.KeysRepeated.Count == 0) return;
        QueueObjectEvent(item, PropertyType.PR_ONKEYREPEAT, KeyParameters(Input.KeysRepeated));
        foreach (int key in Input.KeysRepeated.Order())
        {
            if (!IsInputAvailable(item)) break;
            switch (item.Kind)
            {
                case SceneObjectKind.Menu: case SceneObjectKind.PreviewMenu:
                    if (key is 13 or 32 && (item.Kind == SceneObjectKind.PreviewMenu || Input.KeysClicked.Contains(key)))
                    {
                        int index = item.Control.ActiveIndex;
                        if (index < 0 && item.Kind != SceneObjectKind.PreviewMenu) index = item.MenuItems.FindIndex(m => m.Visible && m.Enabled);
                        if (index >= 0) ActivateMenuItem(item.Name, index);
                    }
                    else if (key == 27) CancelMenu(item);
                    else NavigateMenu(item, key);
                    break;
                case SceneObjectKind.Button:
                    if (key is 13 or 32) ActivateButton(item);
                    break;
                case SceneObjectKind.Slider: case SceneObjectKind.Scrollbar:
                    bool vertical = item.Get(PropertyType.PR_ORIENTATION).AsInt() == 1;
                    int sign = vertical ? key == 40 ? 1 : key == 38 ? -1 : 0 : key == 39 ? 1 : key == 37 ? -1 : 0;
                    if (ControlAxisReversed(item)) sign = -sign;
                    if (sign != 0) ChangeControlValue(item, (int)Math.Clamp((long)item.Get(PropertyType.PR_VALUE).AsInt() + sign * (long)item.Get(PropertyType.PR_SMALLCHANGE).AsInt(), int.MinValue, int.MaxValue));
                    break;
                case SceneObjectKind.Edit: case SceneObjectKind.Memo:
                    string value = item.Get(PropertyType.PR_TEXT).AsString();
                    if (item.Control.Edit.Composition.Length == 0 && (!item.Get(PropertyType.PR_READONLY).AsBool() || key is not (8 or 46 or 13)))
                        item.Set(PropertyType.PR_TEXT, item.Control.Edit.Key(value, key, Input.KeysDown.Contains(16), Input.KeysDown.Contains(17), item.Kind == SceneObjectKind.Memo));
                    QueueObjectEvent(item, PropertyType.PR_ONNOTIFY, [key.ToString(CultureInfo.InvariantCulture), item.Get(PropertyType.PR_TEXT).AsString()]);
                    break;
            }
        }
    }
    private static string[] KeyParameters(IEnumerable<int> keys) => keys.Order().Select(k => k.ToString(CultureInfo.InvariantCulture)).ToArray();
    private void NavigateMenu(SceneObject menu, int key)
    {
        bool preview = menu.Kind == SceneObjectKind.PreviewMenu;
        int direction = key is 38 or 33 || preview && key == 37 ? -1 : key is 40 or 34 || preview && key == 39 ? 1 : 0;
        if (direction == 0 || preview && key is 33 or 34) return;
        var indices = menu.MenuItems.Select((item, index) => (item, index)).Where(p => p.item.ImageVisible).Select(p => p.index).ToArray();
        if (indices.Length == 0) return;
        int current = Array.IndexOf(indices, menu.Control.ActiveIndex);
        int step = !preview && key is 33 or 34 ? Math.Max(1, menu.Get(PropertyType.PR_ROWCOUNT).AsInt()) : 1;
        int next = current < 0 ? direction < 0 ? indices.Length - 1 : 0 : preview ? (current + direction + indices.Length) % indices.Length : Math.Clamp(current + direction * step, 0, indices.Length - 1);
        SetActiveMenuItem(menu, indices[next]);
        if (!preview)
        {
            int rows = menu.Get(PropertyType.PR_ROWCOUNT).AsInt(), top = menu.Get(PropertyType.PR_TOPINDEX).AsInt();
            if (rows > 0) menu.Set(PropertyType.PR_TOPINDEX, Math.Max(0, indices[next] < top ? indices[next] : indices[next] >= top + rows ? indices[next] - rows + 1 : top));
        }
    }
    private void SetControlProperty(SceneObject item, PropertyType property, LmValue value)
    {
        if (property == PropertyType.PR_TEXT && item.Kind is SceneObjectKind.Edit or SceneObjectKind.Memo) item.Control.Edit.Reset(value.AsString());
        if (item.Kind is SceneObjectKind.Slider or SceneObjectKind.Scrollbar or SceneObjectKind.Gauge && property is PropertyType.PR_MIN or PropertyType.PR_MAX or PropertyType.PR_VALUE)
        {
            item.Set(PropertyType.PR_VALUE, ClampControlValue(item, item.Get(PropertyType.PR_VALUE).AsInt()));
            if (item.Kind == SceneObjectKind.Gauge && item.Control.Gauge is { Initialized: true } gauge)
            {
                int target = item.Get(PropertyType.PR_VALUE).AsInt();
                if (target < gauge.Target) gauge.LossUntil = Now + Math.Max(0, item.Get(PropertyType.PR_DURATION).AsInt());
                gauge.Target = target; item.Set(PropertyType.PR_PLAYING, gauge.DisplayValue != target || gauge.LossValue != target);
            }
        }
        if (item.Kind == SceneObjectKind.Button)
        {
            var group = item.Get(PropertyType.PR_GROUPINDEX).AsInt();
            if (group != 0 && property is PropertyType.PR_SELECTED or PropertyType.PR_ALLOWALLUP or PropertyType.PR_GROUPINDEX)
            {
                foreach (var other in Scene.Objects.Where(o => o != item && o.Kind == SceneObjectKind.Button && o.Parent == item.Parent && o.Get(PropertyType.PR_GROUPINDEX).AsInt() == group))
                {
                    if (property == PropertyType.PR_ALLOWALLUP) other.Set(property, value);
                    if (property != PropertyType.PR_ALLOWALLUP && item.Get(PropertyType.PR_SELECTED).AsBool()) other.Set(PropertyType.PR_SELECTED, false);
                }
            }
        }
    }
    private void UpdateControl(SceneObject item)
    {
        var control = item.Control;
        bool paused = item.Get(PropertyType.PR_PAUSED).AsBool() || item.Get(PropertyType.PR_ANIPAUSED).AsBool();
        for (var ancestor = Scene.Find(item.Parent); ancestor is not null; ancestor = Scene.Find(ancestor.Parent)) paused |= ancestor.Get(PropertyType.PR_PAUSED).AsBool();
        if (paused) control.PhaseUntil += Math.Max(0, Now - control.LastUpdate);
        control.LastUpdate = Now;
        if (control.Phase is MenuPhase.Opening or MenuPhase.Closing && Now >= control.PhaseUntil && !IsMenuAwaitingOpening(item))
        {
            if (control.Phase == MenuPhase.Closing)
            { control.Phase = MenuPhase.Closed; QueueObjectEvent(item, PropertyType.PR_ONCLOSED); Scene.Delete(item.Name); return; }
            control.Phase = MenuPhase.Open; QueueObjectEvent(item, PropertyType.PR_ONOPENED);
        }
        if (item.Kind == SceneObjectKind.Button)
        {
            if (AdvanceControlAnimation(item, control.Animation, ControlVisual.ButtonSource(item), paused))
            { control.Clicked = false; QueueObjectEvent(item, PropertyType.PR_ONPLAYEND); }
        }
        else if (item.Kind == SceneObjectKind.PreviewMenu && item.PreviewMenu is { } menu)
        {
            for (int i = 0; i < item.MenuItems.Count && i < menu.Buttons.Count; i++)
            {
                var state = item.MenuItems[i];
                if (state.PlayingSettleImage && item.PreviewSelection is { Complete: false } selected && selected.Index == i)
                { state.Animation.LastUpdate = Now; continue; }
                var image = ControlVisual.ItemImage(menu.Buttons[i], state, control.ActiveIndex == i);
                string owner = item.Get(PropertyType.PR_SOURCE).AsString();
                AdvanceControlAnimation(item, state.Animation, ControlVisual.Relative(owner, image.Path), paused, i, image.Repeat);
                if (!image.Repeat && state.Leaving && state.Animation.Finished)
                {
                    state.Leaving = false; state.ImagePhase = state.Visible ? PreviewImagePhase.PlaybackEnd : PreviewImagePhase.Hidden;
                    AdvanceControlAnimation(item, state.Animation, ControlVisual.Relative(owner, ControlVisual.ItemSource(menu.Buttons[i], state, false)), paused, i, true);
                }
            }
        }
        else if (item.Kind == SceneObjectKind.Gauge) UpdateGauge(item, paused);
    }
    private bool AdvanceControlAnimation(SceneObject owner, ControlAnimation animation, string source, bool paused, int index = -1, bool repeat = false)
    {
        long elapsed = Math.Max(0, Now - animation.LastUpdate); animation.LastUpdate = Now;
        if (!string.Equals(source, animation.Source, StringComparison.OrdinalIgnoreCase))
        {
            if (animation.MotionOwner is { } old) StopCinemaSounds(old);
            animation.MotionOwner = null;
            animation.Source = source; animation.Elapsed = 0; animation.Frame = 0; animation.Finished = false; elapsed = 0;
            LoadControlMotion(owner, animation, index);
        }
        if (animation.MotionOwner is { } motion)
        {
            motion.Set(PropertyType.PR_REPEAT, repeat);
            motion.Set(PropertyType.PR_PAUSED, paused); UpdateCinema(motion);
            if (!paused) animation.Elapsed += elapsed;
            animation.Finished = motion.Cinema!.Clock.IsComplete; animation.Frame = (int)motion.Cinema.Frame;
            if (!animation.Finished || !animation.CompletionPending) return false;
            animation.CompletionPending = false; return true;
        }
        if (paused) return false;
        animation.Elapsed += elapsed;
        if (!controlFrameDurations.TryGetValue(source, out var durations))
        {
            durations = [0];
            if (source.Length > 0 && Files?.Exists(source) == true)
            {
                var bytes = Files.ReadAllBytes(source);
                if (bytes.AsSpan().StartsWith("Gale"u8)) durations = GalDecoder.ReadMetadata(bytes, Expressions.Encoding.GameEncoding).Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray();
            }
            controlFrameDurations[source] = durations;
        }
        long time = animation.Elapsed; int frame = 0;
        if (repeat && durations.Length > 1) time %= durations.Sum(d => (long)d);
        while (frame + 1 < durations.Length && time >= durations[frame]) { time -= durations[frame]; frame++; }
        animation.Frame = frame;
        animation.Finished = animation.Elapsed > 0 && time >= (durations.Length == 0 ? 0 : durations[frame]);
        if (!animation.Finished || !animation.CompletionPending) return false;
        animation.CompletionPending = false; return true;
    }
    private void UpdateGauge(SceneObject item, bool paused)
    {
        var gauge = item.Control.Gauge; int target = item.Get(PropertyType.PR_VALUE).AsInt();
        if (!gauge.Initialized)
        { gauge.Initialized = true; gauge.Target = target; gauge.DisplayValue = gauge.LossValue = target; gauge.LastUpdate = Now; }
        long previous = gauge.LastUpdate, dt = Math.Max(0, Now - previous); gauge.LastUpdate = Now;
        if (paused) { gauge.LossUntil += dt; return; }
        if (target < gauge.Target) gauge.LossUntil = Now + Math.Max(0, item.Get(PropertyType.PR_DURATION).AsInt());
        gauge.Target = target;
        double span = Math.Max(0, (double)item.Get(PropertyType.PR_MAX).AsInt() - item.Get(PropertyType.PR_MIN).AsInt());
        double step = item.Get(PropertyType.PR_DELAY).AsInt() > 0 ? span * dt / item.Get(PropertyType.PR_DELAY).AsInt() : double.PositiveInfinity;
        gauge.DisplayValue = Approach(gauge.DisplayValue, target, step);
        if (gauge.LossValue < gauge.DisplayValue) gauge.LossValue = gauge.DisplayValue;
        else if (Now >= gauge.LossUntil)
        {
            double lossStep = item.Get(PropertyType.PR_DELAY).AsInt() > 0 ? span * Math.Max(0, Now - Math.Max(previous, gauge.LossUntil)) / item.Get(PropertyType.PR_DELAY).AsInt() : double.PositiveInfinity;
            gauge.LossValue = Approach(gauge.LossValue, gauge.DisplayValue, lossStep);
        }
        item.Set(PropertyType.PR_PLAYING, gauge.DisplayValue != target || gauge.LossValue != target);
    }
    private static double Approach(double value, double target, double step) => value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);

    private void LoadControlMotion(SceneObject owner, ControlAnimation animation, int index = -1)
    {
        string source = animation.Source;
        if (!(source.EndsWith(".lmt", StringComparison.OrdinalIgnoreCase) || source.EndsWith(".lcm", StringComparison.OrdinalIgnoreCase)) || Files?.Exists(source) != true) return;
        var target = new SceneObject(owner.Name + "\0state:" + index.ToString(CultureInfo.InvariantCulture), SceneObjectKind.Button, -100000 * (owner.Order + 1) - index);
        var button = index >= 0 ? owner.PreviewMenu?.Buttons.ElementAtOrDefault(index) : null;
        target.Set(PropertyType.PR_LEFT, button?.Left ?? owner.Cinema?.Anchor.X ?? owner.Get(PropertyType.PR_LEFT).AsInt());
        target.Set(PropertyType.PR_TOP, button?.Top ?? owner.Cinema?.Anchor.Y ?? owner.Get(PropertyType.PR_TOP).AsInt());
        LoadCinema(target, source, Files.ReadAllBytes(source)); animation.MotionOwner = target;
    }
    private void StopControlAnimations(SceneObject item)
    {
        foreach (var animation in item.MenuItems.Select(i => i.Animation).Prepend(item.Control.Animation))
            if (animation.MotionOwner is { } motion) StopCinemaSounds(motion);
    }
}
