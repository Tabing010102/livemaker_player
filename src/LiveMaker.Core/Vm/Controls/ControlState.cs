using LiveMaker.Core.Formats.Lpm;

namespace LiveMaker.Core.Vm;

public enum MenuPhase { Opening, Open, Closing, Closed }
public enum ControlPart { Body, Thumb, Decrease, Increase, TrackBefore, TrackAfter }

/// <summary>Transient interaction state, separate from persistent properties and menu check marks.</summary>
public sealed class ControlState
{
    public bool Hovered { get; internal set; }
    public bool Pressed { get; internal set; }
    public bool Held { get; internal set; }
    public bool Clicked { get; internal set; }
    public int ActiveIndex { get; internal set; } = -1;
    public int PressedIndex { get; internal set; } = -1;
    public ControlPart HoverPart { get; internal set; }
    public ControlPart PressedPart { get; internal set; }
    public MenuPhase Phase { get; internal set; } = MenuPhase.Open;
    public long PhaseUntil { get; internal set; }
    internal long LastUpdate { get; set; }
    public ControlAnimation Animation { get; } = new();
    public GaugeState Gauge { get; } = new();
    public EditState Edit { get; } = new();
}

public sealed class ControlAnimation
{
    internal SceneObject? MotionOwner { get; set; }
    public SceneCinema? Cinema => MotionOwner?.Cinema;
    public string Source { get; internal set; } = "";
    public int Frame { get; internal set; }
    public long Elapsed { get; internal set; }
    public long LastUpdate { get; internal set; }
    public bool CompletionPending { get; internal set; }
    public bool Finished { get; internal set; }
    internal void Restart(long now)
    {
        Source = "\0"; Frame = 0; Elapsed = 0; LastUpdate = now; Finished = false;
    }
}

public sealed class GaugeState
{
    public double DisplayValue { get; internal set; }
    public double LossValue { get; internal set; }
    internal bool Initialized { get; set; }
    internal long LastUpdate { get; set; }
    internal long LossUntil { get; set; }
    internal int Target { get; set; }
}
