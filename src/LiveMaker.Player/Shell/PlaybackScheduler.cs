using LiveMaker.Core.Archive;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

/// <summary>Commits interactive VM updates after input. The first update always runs, even on a slow frame.</summary>
internal sealed class PlaybackScheduler(PlaybackClock clock, PerformanceTitle? perfTitle, Func<long, double> elapsedMs)
{
    private const int StepMs = 16, BudgetMs = 12;

    /// <returns>True when max playback started the frame waiting for input.</returns>
    internal bool Update(LmVm vm, long targetNow, long gameTimeOffset, long frameStart, GameFileSystem.ReadBatch? reads = null)
    {
        void Tick(long executedNow)
        {
            vm.Update(checked(executedNow + gameTimeOffset), null, reads);
            perfTitle?.VmUpdated();
        }

        if (clock.IsMax)
        {
            // HasActiveTimeProgression includes a running script as well as timed scene objects.
            if (!vm.HasActiveTimeProgression())
            {
                Tick(clock.Advance(Math.Min(StepMs, clock.LastWallDelta)));
                return true;
            }
            do
            {
                if (vm.State is VmState.Completed or VmState.Faulted or VmState.Terminated) break;
                Tick(clock.Advance(StepMs));
            } while (vm.HasActiveTimeProgression() && elapsedMs(frameStart) < BudgetMs);
        }
        else if (clock.Speed > 1 && targetNow - clock.Now > StepMs)
        {
            do
            {
                Tick(clock.Advance(Math.Min(StepMs, targetNow - clock.Now)));
            } while (clock.Now < targetNow && elapsedMs(frameStart) < BudgetMs);
            // UpdateTarget also computed a fractional remainder for the discarded time.
            if (clock.Now < targetNow) clock.ClampNow(clock.Now);
        }
        else Tick(clock.AdvanceTo(targetNow));
        return false;
    }
}
