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
    // Supported rates are exact multiples of a quarter. Carry fractions across frames and rate changes.
    private int quarters = 4, remainder;
    public double Speed
    {
        get => quarters / 4.0;
        set => quarters = Supports(value) ? (int)(value * 4) : throw new ArgumentOutOfRangeException(nameof(value));
    }
    internal static bool Supports(double rate) => rate is 0.25 or 0.5 or 1 or 2 or 4;
    public long Now { get; private set; }
    internal PlaybackTime Capture(long playback) => new(playback, Speed, remainder, wasPaused);
    internal void Rebase(long wall) => lastWall = wall;
    internal void Restore(PlaybackTime time, long wall)
    {
        Now = time.Now; Speed = time.Speed; remainder = time.Remainder; wasPaused = time.Paused; lastWall = wall;
    }
    public long Update(long wall, bool paused)
    {
        if (wall < lastWall) throw new ArgumentOutOfRangeException(nameof(wall));
        if (!paused && !wasPaused)
        {
            long elapsed = wall - lastWall;
            int fraction = (int)(elapsed % 4) * quarters + remainder;
            Now = checked(Now + elapsed / 4 * quarters + fraction / 4);
            remainder = fraction % 4;
        }
        lastWall = wall; wasPaused = paused; return Now;
    }
}

internal readonly record struct PlaybackTime(long Now, double Speed, int Remainder, bool Paused);
