namespace LiveMaker.Core.Vm;

internal sealed record SavedControlAnimation(string Source, int Frame, long Elapsed, long LastUpdate, bool Pending, bool Finished, SavedCinema? Cinema = null);
internal sealed record SavedGauge(double Display, double Loss, bool Initialized, int Target, long LastUpdate, long LossRemaining);
internal sealed record SavedControl(int ActiveIndex, bool Clicked, MenuPhase Phase, long PhaseRemaining, long LastUpdate,
    SavedControlAnimation Animation, SavedGauge Gauge, int Caret, int Anchor, float ScrollX)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float ScrollY { get; init; }
}

public sealed partial class LmVm
{
    private static PreviewImagePhase RestoredImagePhase(SceneObject owner, SavedObject detail, SavedMenuItem item, int index)
    {
        if (item.ImagePhase is { } phase) return phase;
        // Older supplements saved flags and playback, but not the last SOURCE assignment.
        if (!item.Visible) return PreviewImagePhase.Hidden;
        if (detail.PreviewSelection is { Complete: false } selection && selection.Index == index &&
            owner.PreviewMenu?.Buttons.ElementAtOrDefault(index)?.SelectedImage.Length > 0) return PreviewImagePhase.Settle;
        if (item.Leaving) return PreviewImagePhase.Leave;
        if (detail.Control?.ActiveIndex == index) return PreviewImagePhase.Enter;
        return item.Selected ? PreviewImagePhase.GroupChange : PreviewImagePhase.Base;
    }
    private static SavedControlAnimation SaveControlAnimation(ControlAnimation a, long clock) => new(a.Source, a.Frame, a.Elapsed, a.LastUpdate - clock, a.CompletionPending, a.Finished, CaptureCinema(a.Cinema));
    private SavedControl? SaveControl(SceneObject item)
    {
        if (item.Kind is not (SceneObjectKind.Button or SceneObjectKind.Menu or SceneObjectKind.PreviewMenu or SceneObjectKind.Edit or SceneObjectKind.Memo or SceneObjectKind.MapImage or SceneObjectKind.Slider or SceneObjectKind.Scrollbar or SceneObjectKind.Gauge)) return null;
        long clock = item.SuspendedAt ?? Now; var c = item.Control; var g = c.Gauge; var e = c.Edit;
        return new(c.ActiveIndex, c.Clicked, c.Phase, c.PhaseUntil - clock, c.LastUpdate - clock, SaveControlAnimation(c.Animation, clock),
            new(g.DisplayValue, g.LossValue, g.Initialized, g.Target, g.LastUpdate - clock, g.LossUntil - clock), e.Caret, e.Anchor, e.ScrollX) { ScrollY = e.ScrollY };
    }
    private void RestoreControlAnimation(SceneObject owner, ControlAnimation animation, SavedControlAnimation? saved, int index = -1)
    {
        if (saved is null) return;
        animation.Source = saved.Source; animation.Frame = saved.Frame; animation.Elapsed = saved.Elapsed;
        animation.LastUpdate = Now + saved.LastUpdate; animation.CompletionPending = saved.Pending; animation.Finished = saved.Finished;
        if (saved.Cinema is not null)
        {
            LoadControlMotion(owner, animation, index);
            if (animation.MotionOwner is { } motion) RestoreCinema(motion, saved.Cinema);
        }
    }
    private void RestoreControl(SceneObject item, SavedControl? saved)
    {
        if (saved is null) { item.Control.Edit.Reset(item.Get(Formats.Lsb.PropertyType.PR_TEXT).AsString()); return; }
        var c = item.Control; var g = c.Gauge;
        c.ActiveIndex = saved.ActiveIndex; c.Clicked = saved.Clicked; c.Phase = saved.Phase;
        c.PhaseUntil = Now + saved.PhaseRemaining; c.LastUpdate = Now + saved.LastUpdate;
        RestoreControlAnimation(item, c.Animation, saved.Animation);
        g.DisplayValue = saved.Gauge.Display; g.LossValue = saved.Gauge.Loss; g.Initialized = saved.Gauge.Initialized; g.Target = saved.Gauge.Target;
        g.LastUpdate = Now + saved.Gauge.LastUpdate; g.LossUntil = Now + saved.Gauge.LossRemaining;
        c.Edit.Select(item.Get(Formats.Lsb.PropertyType.PR_TEXT).AsString(), saved.Anchor, saved.Caret); c.Edit.ScrollX = saved.ScrollX;
        c.Edit.ScrollY = saved.ScrollY;
    }
    private static void ShiftControlClock(SceneObject item, long delta)
    {
        var c = item.Control;
        c.PhaseUntil += delta; c.LastUpdate += delta; c.Animation.LastUpdate += delta;
        c.Gauge.LastUpdate += delta; c.Gauge.LossUntil += delta;
        foreach (var entry in item.MenuItems)
        {
            entry.Animation.LastUpdate += delta;
        }
    }
}
