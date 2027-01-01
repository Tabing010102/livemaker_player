using System.Diagnostics;
using System.Runtime.InteropServices;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed class FramePacerTests
{
    [Fact]
    public void DeadlinesIncludeFrameWorkAndRebaseAfterAStall()
    {
        long deadline = 100;
        Assert.Equal(7, FramePacer.AdvanceDeadline(93, 10, ref deadline));
        Assert.Equal(0, FramePacer.AdvanceDeadline(110, 10, ref deadline)); // VSync took the full frame.
        Assert.Equal(0, FramePacer.AdvanceDeadline(123, 10, ref deadline));
        Assert.Equal(6, FramePacer.AdvanceDeadline(124, 10, ref deadline));
        Assert.Equal(0, FramePacer.AdvanceDeadline(180, 10, ref deadline));
        Assert.Equal(9, FramePacer.AdvanceDeadline(181, 10, ref deadline));
    }

    [Fact]
    public void UnlimitedBypassesPendingWaitAndChangingCapStartsANewPeriod()
    {
        using var pacer = new FramePacer();
        pacer.SetTargetFps(1); pacer.SetTargetFps(0);
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 200; i++) pacer.Wait();
        Assert.True(clock.ElapsedMilliseconds < 100);
        pacer.SetTargetFps(1);
        clock.Restart(); pacer.SetTargetFps(20); pacer.Wait();
        Assert.InRange(clock.Elapsed.TotalMilliseconds, 45, 250);
        Assert.Equal(20, pacer.TargetFps);
        pacer.Dispose(); pacer.Dispose();
        Assert.Throws<ObjectDisposedException>(pacer.Wait);
        Assert.Throws<ObjectDisposedException>(() => pacer.SetTargetFps(60));
    }

    [Fact]
    public void WindowsSixtyHzBlocksWithLowThreadCpuAndNoAccumulatedOversleep()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows waitable timer test.");
        using var pacer = new FramePacer();
        pacer.SetTargetFps(60); pacer.Wait();
        long cpu = ThreadTime();
        var clock = Stopwatch.StartNew();
        pacer.SetTargetFps(60);
        for (int i = 0; i < 60; i++) pacer.Wait();
        clock.Stop();
        var used = TimeSpan.FromTicks(ThreadTime() - cpu);
        Assert.InRange(clock.Elapsed.TotalMilliseconds, 980, 1200);
        // Windows charges thread time in coarse scheduler quanta. Allow two full 15.625 ms ticks.
        Assert.InRange(used.TotalMilliseconds, 0, 35);
    }

    private static long ThreadTime()
    {
        Assert.True(GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user));
        return kernel + user;
    }
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern bool GetThreadTimes(nint thread, out long created, out long exited, out long kernel, out long user);
}
