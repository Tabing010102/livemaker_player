using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Text;

namespace LiveMaker.Player;

public static class FocusPolicy
{
    public static bool PauseOnInactive(GameOptions options, GameFileSystem files, LmEncoding encoding)
    {
        if (options.Hidden || options.VirtualTime || options.FrameDriver is not null || options.Scenario is not null) return false;
        if (options.Inactive != "project") return options.Inactive == "pause";
        if (files.Exists("live.lpb")) return LpbProject.Read(files.ReadAllBytes("live.lpb"), encoding.GameEncoding).StopOnDeactive;
        return files.Exists("live.lpr") && LprProject.Read(files.ReadAllBytes("live.lpr"), encoding).Get("Setting", "StopOnDeactive", "0") == "1";
    }
}

/// <summary>Freezes the host clock without introducing a catch-up jump after focus is restored.</summary>
public sealed class PlaybackClock
{
    private long lastWall;
    private bool wasPaused;
    private double fraction;
    private long lastWallDelta;
    private bool max;
    public double Speed
    {
        get;
        private set;
    }
    public bool IsMax => max;
    public long Now { get; private set; }
    public long LastWallDelta => lastWallDelta;
    internal static bool Supports(double rate) => double.IsFinite(rate) && rate >= 0.01 && rate <= 100;
    public PlaybackClock() => Speed = 1;
    public void SetRate(double rate)
    {
        if (!Supports(rate)) throw new ArgumentOutOfRangeException(nameof(rate));
        Speed = rate; max = false;
    }
    public void SetMax() { max = true; }
    public long Update(long wall, bool paused)
    {
        long target = UpdateTarget(wall, paused);
        Now = target;
        return Now;
    }
    // Before the VM starts, max has no work to drive its clock. Keep the splash on real time.
    internal long UpdateSplash(long wall, bool paused) => max ? Advance(SampleWall(wall, paused)) : Update(wall, paused);

    private long SampleWall(long wall, bool paused)
    {
        if (wall < lastWall) throw new ArgumentOutOfRangeException(nameof(wall));
        lastWallDelta = wall - lastWall;
        long elapsed = paused || wasPaused ? 0 : lastWallDelta;
        lastWall = wall; wasPaused = paused;
        return elapsed;
    }
    /// <summary>Returns the logical target for this wall-clock sample without executing it.</summary>
    internal long UpdateTarget(long wall, bool paused)
    {
        long elapsed = SampleWall(wall, paused);
        if (max || elapsed == 0) return Now;
        double scaled = elapsed * Speed + fraction;
        long whole = checked((long)Math.Floor(scaled));
        fraction = scaled - whole;
        return checked(Now + whole);
    }
    /// <summary>Commits one already-budgeted logical step, used by high-rate and max playback.</summary>
    internal long Advance(long milliseconds)
    {
        if (milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        Now = checked(Now + milliseconds); return Now;
    }
    internal long AdvanceTo(long target)
    {
        if (target < Now) throw new ArgumentOutOfRangeException(nameof(target));
        Now = target; return Now;
    }
    /// <summary>Discard an unexecuted target after a frame budget is exhausted.</summary>
    public void ClampNow(long actualNow)
    {
        if (actualNow < 0) throw new ArgumentOutOfRangeException(nameof(actualNow));
        Now = actualNow; fraction = 0;
    }
    internal PlaybackTime Capture(long playback) => new(playback, Speed, (int)Math.Clamp(Math.Floor(fraction * 4), 0, 3), wasPaused, max, fraction);
    internal void Rebase(long wall) => lastWall = wall;
    internal void Restore(PlaybackTime time, long wall)
    {
        if (!time.IsMax && !Supports(time.Speed) || time.Fraction is < 0 or >= 1 || time.Remainder is < 0 or > 3)
            throw new ArgumentOutOfRangeException(nameof(time));
        Now = time.Now;
        Speed = time.IsMax ? 1 : time.Speed;
        max = time.IsMax;
        fraction = time.Fraction == 0 && time.Remainder != 0 ? time.Remainder / 4.0 : time.Fraction;
        wasPaused = time.Paused; lastWall = wall; lastWallDelta = 0;
    }
}

internal readonly record struct PlaybackTime(long Now, double Speed, int Remainder, bool Paused, bool IsMax = false, double Fraction = 0);
