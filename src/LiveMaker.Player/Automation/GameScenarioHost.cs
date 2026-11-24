using System.Numerics;
using System.Text.Json;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Automation;

/// <summary>Scenario actions pass through SceneInput; named clicks must pass the same topmost hit test as a pointer.</summary>
public sealed class GameScenarioHost : IScenarioHost
{
    private GameFrame frame = null!;
    private Vector2 pointer;
    private int phase;
    private PlayerInput pending = null!;
    public long Now => frame.Now;
    public void SetFrame(GameFrame value)
    {
        frame = value;
        pending = Mouse(pointer);
    }
    private void Apply(PlayerInput input) => pending = input;
    public void FlushInput()
    {
        if (frame.InputRouter is { } router) router(pending); else frame.Input.Apply(pending, Now);
    }
    public void BeginStep() { phase = 0; }
    private PlayerInput Mouse(Vector2 point) => new(point, true, false, false, false, 0, [], [], [], "", "", 0);
    private bool Stable => (frame.Vm.Flip?.Progress(frame.GameTime) ?? 1) >= 1;
    private static bool Named(string name, ScenarioStep step) => step.Prefix ? name.StartsWith(step.Target!, StringComparison.Ordinal) : name == step.Target;
    private SceneHit? Find(ScenarioStep step, bool requireInput = true) => frame.Presenter.Hits.LastOrDefault(h => (!requireInput || frame.Vm.IsInputAvailable(h.Owner)) &&
        (step.Index is null || h.MenuIndex == step.Index) && (Named(h.Owner.Name, step) || h.MenuIndex >= 0 && Named(h.Owner.MenuItems[h.MenuIndex].Name, step)) &&
        (!requireInput || h.MenuIndex < 0 || step.Action == "move" || h.Owner.MenuItems[h.MenuIndex].Enabled));
    private string VisibleText => string.Join('\n', frame.Vm.Scene.DrawOrder().Where(AncestorsVisible)
        .Select(o => o.TextPlayback?.VisibleText ?? o.Get(PropertyType.PR_TEXT).AsString()).Where(t => t.Length > 0));
    public bool Matches(ScenarioStep step, long elapsed)
    {
        if (step.Ms is { } ms && elapsed < ms || step.Page is { } page && frame.Vm.PageCount < page || step.Text is { } text && !VisibleText.Contains(text, StringComparison.Ordinal)) return false;
        if (step.MinHistory is { } histories && frame.Vm.History.Count < histories || step.MinRead is { } reads && frame.Vm.ReadMarks.Count < reads) return false;
        if (step.Target is not null)
        {
            if (!Stable || Find(step, step.InputAvailable != false) is not { } targetHit) return false;
            if (step.InputAvailable is { } expectedInput && (frame.Vm.IsInputAvailable(targetHit.Owner) &&
                (targetHit.MenuIndex < 0 || targetHit.Owner.MenuItems[targetHit.MenuIndex].Enabled) && TryPoint(targetHit, out _)) != expectedInput) return false;
        }
        foreach (var target in step.Targets)
            if (!Stable || Find(step with { Target = target }) is not { } hit || !TryPoint(hit, out _)) return false;
        if (step.Menu && (!Stable || !frame.Presenter.Hits.Any(h => h.MenuIndex >= 0 && h.Owner.Kind == SceneObjectKind.Menu && frame.Vm.IsInputAvailable(h.Owner)))) return false;
        if (step.Slot is { } slot && (frame.Vm.GetSaveCaption(slot).Length == 0 || step.Caption is { } caption && !frame.Vm.GetSaveCaption(slot).Contains(caption, StringComparison.Ordinal))) return false;
        if (step.Component is { } name)
        {
            var item = frame.Vm.Scene.Find(name);
            bool visible = item is not null && frame.Vm.Scene.DrawOrder().Contains(item) && AncestorsVisible(item);
            if (visible != step.Visible) return false;
            if (step.InputAvailable is { } available && (visible && item is not null && frame.Vm.IsInputAvailable(item) &&
                frame.Presenter.Hits.Any(h => h.Owner == item && (h.MenuIndex < 0 || item.MenuItems[h.MenuIndex].Enabled) && TryPoint(h, out _))) != available) return false;
            if (step.TextState is { } state)
            {
                if (item?.TextPlayback is not { Finished: false, VisibleText.Length: > 0 } playback) return false;
                if (string.IsNullOrWhiteSpace(playback.VisibleText)) return false;
                bool complete = playback.AtPageBoundary || !playback.Playing || item.Get(PropertyType.PR_TEXTPAUSED).AsBool();
                if (complete != (state == "complete")) return false;
                if (step.TextFraction is { } fraction)
                {
                    var glyphs = playback.PageGlyphs.Where(p => p.Glyph is CharacterGlyph or ImageGlyph or VariableGlyph { IsHistory: false }).ToArray();
                    if (glyphs.Length == 0 || glyphs.Count(p => p.LayoutIndex < playback.GlyphIndex) / (double)glyphs.Length < fraction) return false;
                }
            }
            if (step.Property is { } property)
            {
                if (!Enum.TryParse<PropertyType>(property, out var id)) throw new InvalidDataException($"Unknown property {property}.");
                if (item is null || frame.Vm.GetProperty(name, id).AsString() != step.Value) return false;
            }
        }
        if (step.SavedState is { } savedSlot && !MatchesSavedState(savedSlot)) return false;
        if (step.Action == "advance" && frame.Vm.Input.LeftDown)
        {
            pointer = new(frame.Vm.Input.MouseX, frame.Vm.Input.MouseY);
            Apply(Mouse(pointer) with { LeftReleased = true });
        }
        return true;
    }
    private bool AncestorsVisible(SceneObject item)
    {
        var visited = new HashSet<SceneObject>();
        while (visited.Add(item))
        {
            if (!item.Get(PropertyType.PR_VISIBLE).AsBool()) return false;
            if (frame.Vm.Scene.Find(item.Parent) is not { } parent) return true;
            item = parent;
        }
        return false;
    }
    public bool Perform(ScenarioStep step)
    {
        if (frame.Vm.State == VmState.Ready && step.Action is "load" or "save") return false;
        if (frame.IsInputBlocked?.Invoke() == true && (step.Action is "text" or "drag" || step.Target is not null && step.Action is "click" or "move")) return false;
        switch (step.Action)
        {
            case "click": case "move":
                if (phase == 0)
                {
                    if (!Stable) return false;
                    if (step.Target is not null)
                    {
                        if (Find(step) is not { } hit || !TryPoint(hit, out pointer, step.Action == "move" ? 0 : step.Button == "right" ? 2 : 1)) return false;
                    }
                    else pointer = new(step.X!.Value, step.Y!.Value);
                    var input = Mouse(pointer);
                    Apply(step.Action == "move" ? input : step.Button == "right" ? input with { RightPressed = true, RightDown = true } : input with { LeftPressed = true });
                    phase++; return step.Action == "move";
                }
                Apply(step.Button == "right" ? Mouse(pointer) with { RightReleased = true } : Mouse(pointer) with { LeftReleased = true });
                return true;
            case "key":
                ScenarioKeys.TryGet(step.Key!, out var keys);
                var keyboard = phase++ == 0 ? Mouse(pointer) with { PressedKeys = keys, DownKeys = keys } : Mouse(pointer) with { ReleasedKeys = keys };
                if (frame.Window is { } window)
                {
                    bool before = window.Fullscreen;
                    keyboard = window.ApplyShortcuts(keyboard);
                    if (before != window.Fullscreen) frame.Vm.Expressions.Resolve("@FullScr")!.Set(window.Fullscreen);
                }
                Apply(keyboard); return phase > 1;
            case "text":
                if (frame.Vm.FocusedControl?.Kind is not (SceneObjectKind.Edit or SceneObjectKind.Memo)) return false;
                Apply(Mouse(pointer) with { Text = step.Text! }); return true;
            case "capture": Capture(step.Name!); return true;
            case "save":
                if (!frame.Vm.SaveGame(step.Slot!.Value, step.Caption!)) throw new InvalidOperationException("Save was rejected.");
                File.WriteAllText(StatePath(step.Slot.Value), JsonSerializer.Serialize(CaptureSavedState(), ScenarioJson.Default.ScenarioSavedState));
                return true;
            case "load":
                if (!frame.Vm.LoadGame(step.Slot!.Value)) throw new InvalidOperationException("Save slot is unavailable.");
                return true;
            case "drag": return Drag(step);
            default: throw new InvalidOperationException($"Unsupported action {step.Action}.");
        }
    }
    private bool TryPoint(SceneHit hit, out Vector2 point, int button = 1)
    {
        point = new(hit.Bounds.X + hit.Bounds.Width / 2, hit.Bounds.Y + hit.Bounds.Height / 2);
        if (Valid(point)) return true;
        // Transparent centers are common on arrow/slider masks. Search the actual rendered pixels.
        for (int y = 0; y < hit.Bounds.Height; y++)
            for (int x = 0; x < hit.Bounds.Width; x++)
            {
                point = new(hit.Bounds.X + x + .5f, hit.Bounds.Y + y + .5f);
                if (Valid(point)) return true;
            }
        return false;
        bool Valid(Vector2 p) => frame.Presenter.HitTest(p, button) is { } actual && actual.Owner == hit.Owner && actual.MenuIndex == hit.MenuIndex && actual.Part == hit.Part;
    }
    private bool Drag(ScenarioStep step)
    {
        var hit = frame.Presenter.Hits.LastOrDefault(h => Named(h.Owner.Name, step) && h.Part == ControlPart.Thumb);
        if (hit?.Track is not { } track) return false;
        if (phase == 0)
        {
            if (!TryPoint(hit, out pointer)) return false;
            Apply(Mouse(pointer) with { LeftPressed = true }); phase++; return false;
        }
        if (phase == 1)
        {
            pointer = hit.Owner.Get(PropertyType.PR_ORIENTATION).AsInt() == 1
                ? new(track.X + track.Width / 2, track.Y + hit.ThumbLength / 2 + (track.Height - hit.ThumbLength) * step.Fraction!.Value)
                : new(track.X + hit.ThumbLength / 2 + (track.Width - hit.ThumbLength) * step.Fraction!.Value, track.Y + track.Height / 2);
            Apply(Mouse(pointer)); phase++; return false;
        }
        Apply(Mouse(pointer) with { LeftReleased = true }); return true;
    }
    public void Advance()
    {
        if (frame.IsInputBlocked?.Invoke() == true) return;
        // Do not accidentally choose a branch while waiting for another condition.
        if (frame.Vm.Input.LeftDown || frame.Presenter.ConfirmTarget() is { MenuIndex: < 0 })
        {
            frame.Input.AutoClick(); pointer = new(frame.Vm.Input.MouseX, frame.Vm.Input.MouseY); pending = Mouse(pointer);
        }
    }
    public void Capture(string name) => frame.CaptureName = name;
    private string StatePath(int slot) => Path.Combine(frame.Vm.Files?.SaveDirectory ?? throw new InvalidOperationException("Scenario checkpoints require --save-dir."),
        "scenario-state-" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json");
    private ScenarioMessage[] Messages() => frame.Vm.Scene.DrawOrder().Where(AncestorsVisible).Where(o => o.TextPlayback is { Finished: false }).Select(o =>
    {
        var text = o.TextPlayback!;
        return new ScenarioMessage(o.Name, text.Origin.Script, text.Origin.Instruction, text.PageIndex, text.VisibleText,
            text.DisplayOnly, text.AtPageBoundary, text.Playing, o.Get(PropertyType.PR_TEXTPAUSED).AsBool());
    }).ToArray();
    private ScenarioSavedState CaptureSavedState() => new(Messages(), frame.Vm.History.Select(h => new ScenarioHistory(h.Group, h.Text, h.Script, h.Command, h.Page)).ToArray(), frame.Vm.ReadMarks.ToArray());
    private bool MatchesSavedState(int slot)
    {
        var saved = JsonSerializer.Deserialize(File.ReadAllText(StatePath(slot)), ScenarioJson.Default.ScenarioSavedState) ?? throw new InvalidDataException("Empty scenario checkpoint.");
        var current = CaptureSavedState();
        // A restored half-page may reveal more characters by the first rendered frame, but may
        // neither switch page nor lose its prefix. Read marks are persistent and may only grow.
        return saved.Messages.All(m => current.Messages.Any(n => n.Name == m.Name && n.Script == m.Script && n.Command == m.Command && n.Page == m.Page &&
                n.DisplayOnly == m.DisplayOnly && (!m.Boundary || n.Boundary) && n.Text.StartsWith(m.Text, StringComparison.Ordinal))) &&
            current.History.SequenceEqual(saved.History) && saved.ReadMarks.All(frame.Vm.ReadMarks.Contains);
    }
    public static IReadOnlyList<ScenarioControl> CaptureControls(LmVm vm) => vm.Scene.DrawOrder().Where(o => o.MenuItems.Count > 0).Select(o =>
        new ScenarioControl(o.Name, o.Control.Phase.ToString(), vm.IsInputAvailable(o), o.Control.ActiveIndex, o.Get(PropertyType.PR_SOURCE).AsString(),
            o.MenuItems.Select((item, index) =>
            {
                var button = o.PreviewMenu is { } menu && index < menu.Buttons.Count ? menu.Buttons[index] : null;
                string Relative(string source) => ControlVisual.Relative(o.Get(PropertyType.PR_SOURCE).AsString(), source);
                return new ScenarioMenuItem(item.Name, item.Enabled, item.Visible, item.Selected, o.Control.ActiveIndex == index, item.Settled, item.Leaving,
                    button is null ? "" : Relative(ControlVisual.ItemSource(button, item, o.Control.ActiveIndex == index)), item.Animation.Source, item.Animation.Frame,
                    button is null ? "" : Relative(button.Source), button is null ? "" : Relative(button.DisabledImage));
            }).ToArray())).ToArray();
    public ScenarioSnapshot Snapshot() => new(Now, frame.Vm.PageCount, frame.Vm.Location?.ToString() ?? "", VisibleText,
        frame.Presenter.Hits.Select(h => new ScenarioTarget(h.Owner.Name, h.Owner.Kind.ToString(), h.MenuIndex >= 0 ? h.Owner.MenuItems[h.MenuIndex].Name : "", h.MenuIndex,
            frame.Vm.IsInputAvailable(h.Owner) && (h.MenuIndex < 0 || h.Owner.MenuItems[h.MenuIndex].Enabled), h.Bounds.X, h.Bounds.Y, h.Bounds.Width, h.Bounds.Height)).ToArray())
        { Controls = CaptureControls(frame.Vm), Messages = Messages(), HistoryCount = frame.Vm.History.Count, ReadCount = frame.Vm.ReadMarks.Count };
}
