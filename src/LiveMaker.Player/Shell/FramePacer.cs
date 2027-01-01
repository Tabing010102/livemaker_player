using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LiveMaker.Player.Shell;

/// <summary>Window-thread frame cap. The deadline includes time already spent in SwapBuffers.</summary>
internal sealed class FramePacer : IDisposable
{
    private const uint HighResolution = 0x2, TimerAllAccess = 0x1f0003;
    private readonly SafeWaitHandle? timer;
    private long period, nextDeadline;
    private bool disposed;
    internal int TargetFps { get; private set; }

    internal FramePacer()
    {
        if (!OperatingSystem.IsWindows()) return;
        timer = CreateWaitableTimerExW(0, 0, HighResolution, TimerAllAccess);
        if (timer.IsInvalid) // Before Windows 10 1803 the high-resolution flag is unavailable.
        {
            timer.Dispose();
            timer = CreateWaitableTimerExW(0, 0, 0, TimerAllAccess);
        }
    }

    internal void SetTargetFps(int fps)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(fps);
        TargetFps = fps;
        period = fps == 0 ? 0 : Math.Max(1, Stopwatch.Frequency / fps);
        nextDeadline = Stopwatch.GetTimestamp() + period;
    }

    internal static long AdvanceDeadline(long now, long period, ref long deadline)
    {
        long remaining = deadline - now;
        deadline = (remaining < -2 * period ? now : deadline) + period;
        return Math.Max(0, remaining);
    }

    internal void Wait()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (TargetFps == 0) return;
        long remaining = AdvanceDeadline(Stopwatch.GetTimestamp(), period, ref nextDeadline);
        // At most one period (<= 1 second). TimeSpan ticks and Win32 relative times both use 100 ns.
        var delay = Stopwatch.GetElapsedTime(0, remaining);
        if (delay.Ticks <= TimeSpan.TicksPerMillisecond / 4) return;
        long relative = -delay.Ticks;
        if (timer is { IsInvalid: false } && SetWaitableTimer(timer, in relative, 0, 0, 0, false) &&
            WaitForSingleObject(timer, uint.MaxValue) == 0) return;
        Thread.Sleep((int)Math.Ceiling(delay.TotalMilliseconds));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer?.Dispose();
    }

    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);
    [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long dueTime, int period, nint callback, nint state, bool resume);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
}
