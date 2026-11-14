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
    public long Now { get; private set; }
    public long Update(long wall, bool paused)
    {
        if (wall < lastWall) throw new ArgumentOutOfRangeException(nameof(wall));
        if (!paused && !wasPaused) Now += wall - lastWall;
        lastWall = wall; wasPaused = paused; return Now;
    }
}
