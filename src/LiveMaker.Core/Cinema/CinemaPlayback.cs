namespace LiveMaker.Core.Cinema;

/// <summary>A deterministic host-controlled clock, including native large-step loop wrapping.</summary>
public sealed class CinemaPlayback
{
    public TimeSpan Position { get; private set; }
    public bool IsComplete { get; private set; }
    public bool Paused { get; set; }
    public bool Repeat { get; set; }
    public double FramesPerSecond { get; }

    public CinemaPlayback(double framesPerSecond = 60)
    {
        if (!double.IsFinite(framesPerSecond) || framesPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        FramesPerSecond = framesPerSecond;
    }

    public static long ToFrame(TimeSpan time, double framesPerSecond = 60) =>
        checked((long)Math.Round(time.TotalSeconds * framesPerSecond, MidpointRounding.ToEven));

    public void Seek(TimeSpan position)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(position, TimeSpan.Zero);
        Position = position;
        IsComplete = false;
    }

    internal void Restore(TimeSpan position, bool complete)
    {
        Seek(position); IsComplete = complete;
    }

    /// <summary>Returns a document frame. Callers detect the completion edge to queue ONPLAYEND.</summary>
    public long Advance(TimeSpan delta, CinemaTimeline timeline)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(timeline);
        if (!Paused && !IsComplete) Position += delta;
        long frame = ToFrame(Position, FramesPerSecond);
        long duration = timeline.DurationFrames;
        if (duration <= 0) { IsComplete = !Repeat; return -1; }
        if (frame < duration) return frame;
        if (!Repeat) { IsComplete = true; return duration - 1; }
        // TLiveCinema and component motion reset the timer after this exact wrap operation.
        frame = Math.Min(frame % duration + timeline.RepeatStartFrame, duration - 1);
        Position = TimeSpan.FromSeconds((double)frame / FramesPerSecond);
        return frame;
    }
}
