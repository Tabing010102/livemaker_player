using System.Globalization;

namespace LiveMaker.Player.Diagnostics;

internal readonly record struct ActualSpeedState(double? Actual, bool Stationary);
internal sealed record SpeedDialogSnapshot(double Speed, bool IsMax);

/// <summary>Samples logical game milliseconds against active wall-clock milliseconds.</summary>
internal sealed class ActualSpeedTracker
{
    private long? wallStart, gameStart;
    public double? ActualSpeed { get; private set; }
    public bool IsStationary { get; private set; }

    public void Reset()
    {
        wallStart = gameStart = null; ActualSpeed = null; IsStationary = false;
    }

    public void Observe(long gameTime, long activeWallTime, bool paused, bool splash, bool stationary)
    {
        if (paused || splash) { Reset(); return; }
        IsStationary = stationary;
        if (wallStart is not { } wall || gameStart is not { } game)
        {
            wallStart = activeWallTime; gameStart = gameTime; return;
        }
        long wallDelta = activeWallTime - wall;
        if (wallDelta < 0) { Reset(); return; }
        if (wallDelta >= 500)
        {
            ActualSpeed = wallDelta == 0 ? null : Math.Max(0, (gameTime - game) / (double)wallDelta);
            IsStationary = stationary || gameTime == game;
            wallStart = activeWallTime; gameStart = gameTime;
        }
    }
}

internal static class PlaybackSpeedText
{
    internal static string Number(double value) => value >= 10
        ? value.ToString("0.#", CultureInfo.InvariantCulture)
        : value.ToString("0.##", CultureInfo.InvariantCulture);

    internal static string Label(double target, bool isMax, double? actual, bool stationary)
    {
        if (isMax) return stationary || actual is null ? "max" : Number(actual.Value) + "× (max)";
        if (target == 1) return "1×";
        if (actual is null || Math.Abs(actual.Value - target) / target <= 0.01) return Number(target) + "×";
        return Number(actual.Value) + "× (" + Number(target) + "×)";
    }
}
