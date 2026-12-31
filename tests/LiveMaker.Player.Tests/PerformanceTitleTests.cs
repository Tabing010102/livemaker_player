using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class PerformanceTitleTests
{
    private const int F4 = (int)KeyboardKey.F4, MiB = 1024 * 1024;
    private static readonly PlayerInput Empty = LocalizationOverlay.EmptyInput;
    private static readonly PlayerInput Press = Empty with { PressedKeys = [F4], DownKeys = [F4] };
    private static readonly PlayerInput Release = Empty with { ReleasedKeys = [F4] };

    private sealed class Clock : TimeProvider
    {
        public long Milliseconds { get; set; }
        public int Reads { get; private set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() { Reads++; return Milliseconds; }
    }

    private sealed class Session
    {
        public readonly Clock Clock = new();
        public readonly List<string> Titles = [];
        public VmTitleState Vm = new("物語・中文", 500, VmState.Running, null);
        public RuntimeTotals Totals = new(4 * MiB, 2 * MiB, 2, 2, 1, 32 * MiB, 5, TimeSpan.Zero);
        public int Reads;
        public readonly PerformanceTitle Title;
        public Session(PerformancePage page = PerformancePage.Off)
        {
            Title = PerformanceTitle.Create(new("game") { PerfTitle = page }, new(Vm.GameTitle, Titles.Add),
                () => Vm, Clock, () => { Reads++; return Totals; }, () => new(2, 24 * MiB, MiB / 2, MiB))!;
        }
        public void NextPage() { Title.FilterInput(Press); Title.FilterInput(Release); }
        public void Present(long time) { Clock.Milliseconds = time; Title.Presented(Vm.GameTitle); }
    }

    [Fact]
    public void ResetSessionKeepsThePageAndSamplesOnlyTheNewInstructionCounter()
    {
        var s = new Session(PerformancePage.Vm);
        s.Vm = s.Vm with { Instructions = 50000 }; s.Present(1000);
        s.Title.VmUpdated(); s.Title.SetActualSpeed(8, false);
        s.Vm = new("new game", 0, VmState.Running, null); s.Title.ResetSession();
        Assert.Equal(PerformancePage.Vm, s.Title.Page); Assert.Contains("VM - TPS | - i/s", s.Titles[^1], StringComparison.Ordinal);
        s.Vm = s.Vm with { Instructions = 5 }; s.Title.VmUpdated(); s.Present(2000);
        Assert.Contains("VM 1 TPS | 5 i/s", s.Titles[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void TranslationSwitchPreservesSuffixesAndRestoresCurrentProjectTitle()
    {
        string? translated = "译名"; var titles = new List<string>();
        var caption = new WindowCaption("原題", titles.Add, () => translated);
        Assert.Equal("译名", caption.GameTitle);
        caption.Set("新原題", "metrics", .5f, 2);
        translated = null; caption.Refresh();
        Assert.Equal(new[] { "译名 | 50% | 2× | metrics", "新原題 | 50% | 2× | metrics" }, titles);
    }

    [Fact]
    public void SamplesActualElapsedTimeAndImmediatelyShowsEachPageAndLatestGameTitle()
    {
        var s = new Session();
        s.Title.VmUpdated(); s.Present(10); Assert.Empty(s.Titles); Assert.Equal(0, s.Clock.Reads); Assert.Equal(0, s.Reads);
        s.NextPage();
        Assert.Equal("物語・中文 | [1/3] FPS - | 1% low - FPS | avg/max -/-ms", Assert.Single(s.Titles));
        s.Title.VmUpdated(); s.Present(260); s.Title.VmUpdated(); s.Present(510); s.Present(950);
        Assert.Single(s.Titles); Assert.Equal(1, s.Reads);
        s.Vm = s.Vm with { Instructions = 2500 };
        s.Totals = new(12 * MiB, 12 * MiB, 7, 4, 2, 64 * MiB, 7, TimeSpan.FromSeconds(2.5));
        s.Title.VmUpdated(); s.Present(1260);
        Assert.Equal("物語・中文 | [1/3] FPS 3.2 | 1% low - FPS | avg/max 333.3/440.0ms", s.Titles[^1]);
        Assert.Equal(2, s.Reads);

        s.Vm = s.Vm with { State = VmState.Waiting, Location = new(@"章\分岐.lsb", 19, 120) };
        s.NextPage(); Assert.Equal("物語・中文 | [2/3] VM 2.4 TPS | 1600 i/s | Waiting 分岐.lsb pc19 | cap 60, VSync off, speed 1×", s.Titles[^1]);
        s.Vm = s.Vm with { GameTitle = "第二章・夜" }; s.Present(1270);
        Assert.Equal("第二章・夜 | [2/3] VM 2.4 TPS | 1600 i/s | Waiting 分岐.lsb pc19 | cap 60, VSync off, speed 1×", s.Titles[^1]);
        s.NextPage(); Assert.Equal("第二章・夜 | [3/3] Heap 12MiB Alloc 8.0MiB/s GC 5/2/1 | WS 64MiB T7 CPU 200% | Font map 24.0MiB (WS 0.5) managed 1.0MiB", s.Titles[^1]);
        Assert.Equal(2, s.Reads); // Switching pages does not manufacture a short measurement interval.
        s.Present(2259); Assert.Equal(2, s.Reads);
        s.Present(2260); Assert.Equal(3, s.Reads);
        Assert.Equal("第二章・夜 | [3/3] Heap 12MiB Alloc 0.0MiB/s GC 0/0/0 | WS 64MiB T7 CPU 0% | Font map 24.0MiB (WS 0.5) managed 1.0MiB", s.Titles[^1]);
        s.Vm = s.Vm with { GameTitle = "終章" }; s.NextPage(); Assert.Equal("終章", s.Titles[^1]);
        int clockReads = s.Clock.Reads, writes = s.Titles.Count;
        s.Title.VmUpdated(); s.Present(8000); Assert.Equal(clockReads, s.Clock.Reads); Assert.Equal(writes, s.Titles.Count);
        s.NextPage(); Assert.Contains("FPS - | 1% low -", s.Titles[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void PhysicalScaleAndSpeedComposeWithEveryPageAndLatestTitle()
    {
        var s = new Session();
        // A 1600×900 framebuffer on a 150% desktop fits 1200×900 content, leaving horizontal bars.
        float fit = Presentation.Viewport.Fit(800, 600, 1600, 900).Scale;
        s.Title.Presented(s.Vm.GameTitle, fit); Assert.Equal("物語・中文 | 150%", Assert.Single(s.Titles));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++) s.Title.Presented(s.Vm.GameTitle, fit);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread()); Assert.Single(s.Titles);
        s.NextPage(); Assert.StartsWith("物語・中文 | 150% | [1/3]", s.Titles[^1], StringComparison.Ordinal);
        s.Title.SetTiming(30, true, 2); s.NextPage();
        Assert.StartsWith("物語・中文 | 150% | 2× | [2/3]", s.Titles[^1], StringComparison.Ordinal);
        Assert.EndsWith("cap 30, VSync on, speed 2×", s.Titles[^1], StringComparison.Ordinal);
        s.Vm = s.Vm with { GameTitle = "終章" }; s.Title.Presented(s.Vm.GameTitle, fit); s.NextPage();
        Assert.StartsWith("終章 | 150% | 2× | [3/3]", s.Titles[^1], StringComparison.Ordinal);
        s.NextPage(); Assert.Equal("終章 | 150% | 2×", s.Titles[^1]);
        s.Title.SetTiming(60, false, 1); s.Title.Presented(s.Vm.GameTitle, 1); Assert.Equal("終章", s.Titles[^1]);
        Assert.Equal("99.9%", WindowCaption.ScaleLabel(Presentation.Viewport.Fit(800, 600, 799, 600).Scale));
        Assert.Equal(">100%", WindowCaption.ScaleLabel(1.0002f));
    }

    [Fact]
    public void OnePercentLowUsesNearestRankAndExpiresOldFrames()
    {
        var h = new FrameHistory(); h.Add(80); h.Add(40);
        for (int i = 0; i < 97; i++) h.Add(10);
        Assert.Null(h.LowFps(1000));
        h.Add(10); Assert.Equal(25.0, h.LowFps(1000)); // 99th of 100 is 40ms, not the 80ms maximum.
        for (int i = 0; i < 500; i++) h.Add(40);
        for (int i = 0; i < 600; i++) h.Add(8);
        Assert.Equal(125.0, h.LowFps(1000)); h.Clear(); Assert.Null(h.LowFps(1000));
    }

    [Fact]
    public void RollingLowSpansMultipleSecondsAndFramesContinueWhileVmPaused()
    {
        var s = new Session(PerformancePage.Frames);
        for (int i = 1; i <= 100; i++) s.Present(i * 10);
        Assert.Contains("FPS 100 | 1% low - FPS", s.Titles[^1], StringComparison.Ordinal);
        for (int i = 101; i <= 200; i++) s.Present(i * 10);
        Assert.Contains("FPS 100 | 1% low 100 FPS | avg/max 10.0/10.0ms", s.Titles[^1], StringComparison.Ordinal);
        s.NextPage();
        Assert.Contains("[2/3] VM 0 TPS | 0 i/s", s.Titles[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void BetweenRefreshesFrameAccountingAndOrdinaryInputAllocateNothing()
    {
        var s = new Session(PerformancePage.Frames);
        var ordinary = Empty with { PressedKeys = new List<int> { 65 }, DownKeys = new List<int> { 65 } };
        void Frame(int time) { s.Title.FilterInput(ordinary); s.Title.VmUpdated(); s.Present(time); }
        Frame(1); Frame(2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int t = 3; t < 999; t++) Frame(t);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated); Assert.Single(s.Titles); Assert.Equal(1, s.Reads);
    }

    [Fact]
    public void PlainF4IsConsumedUntilReleaseWithoutTakingAltF4OrOtherInput()
    {
        var s = new Session();
        foreach (var modifier in new[] { KeyboardKey.LeftAlt, KeyboardKey.RightAlt, KeyboardKey.LeftControl, KeyboardKey.RightShift, KeyboardKey.LeftSuper })
        {
            var chord = Press with { DownKeys = [(int)modifier, F4] };
            Assert.Same(chord, s.Title.FilterInput(chord)); Assert.Same(Release, s.Title.FilterInput(Release));
        }
        Assert.Empty(s.Titles);
        var mixed = Press with { PressedKeys = [65, F4], DownKeys = [65, F4], Text = "あ", Composition = "文" };
        var filtered = s.Title.FilterInput(mixed);
        Assert.Equal([65], filtered.PressedKeys); Assert.Equal([65], filtered.DownKeys);
        Assert.Equal("あ", filtered.Text); Assert.Equal("文", filtered.Composition);
        // Repeated or held press, then a release after Alt has been pressed: never leak a lone release or toggle again.
        Assert.Empty(s.Title.FilterInput(Press).PressedKeys);
        Assert.Empty(s.Title.FilterInput(Empty with { DownKeys = [F4] }).DownKeys);
        filtered = s.Title.FilterInput(Release with { ReleasedKeys = [F4, 66], DownKeys = [(int)KeyboardKey.RightAlt] });
        Assert.Equal([66], filtered.ReleasedKeys); Assert.Equal([(int)KeyboardKey.RightAlt], filtered.DownKeys); Assert.Single(s.Titles);
        s.NextPage(); Assert.Contains("[2/3]", s.Titles[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void AutomationAndVerificationIgnoreEvenExplicitStartupPages()
    {
        var o = PlayerCommandLine.Parse(["game", "--perf-title", "3"]);
        Assert.Equal(PerformancePage.Runtime, o.PerfTitle);
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--perf-title", "4"]));
        GameOptions[] cases = [o with { Hidden = true }, o with { VirtualTime = true }, o with { Scenario = "scenario" },
            o with { Report = "visible-verification" }, o with { AutoClick = true }, o with { PerfLog = "perf", Hidden = true },
            o with { Frames = 3 }, o with { ExitMs = 10 }, o with { FrameDriver = _ => { } }, o with { CollectCoverage = true }];
        foreach (var options in cases)
            Assert.Null(PerformanceTitle.Create(options, new("検証", _ => throw new InvalidOperationException()),
                () => throw new InvalidOperationException(), new Clock(), () => throw new InvalidOperationException()));
    }
}
