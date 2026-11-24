using System.Runtime.Versioning;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

[Collection("Player paths"), SupportedOSPlatform("windows")]
public sealed class UiSnapshotPathsTests
{
    private static string Destination()
    {
        var dir = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(dir)) Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for the offscreen path UI snapshots.");
        return Directory.CreateDirectory(dir).FullName;
    }

    [Fact]
    public void CaptureThreeRecentGamesAndEmptyLauncherWithoutActivation()
    {
        var dir = Destination(); var root = PathTests.Scratch(); using var isolate = new PathTests.IsolateLocal(root); isolate.Enter();
        var store = new RecentGames(Assert.Fail); string log = Path.Combine(root, "launcher.log");
        void Capture(bool chinese, string name) => new Win32Launcher(store, new(chinese), log, Assert.Fail).Choose(activate: false, shown: hwnd =>
        {
            // Print ONLY this window; the fallback repaints its children if DWM omitted the client.
            try { UiSnapshotFontDialogTests.Capture(hwnd, dir, name); }
            finally { PathNative.PostMessageW(hwnd, 0x10, 0, 0); }
        });
        Capture(true, "launcher-empty");
        string Game(string name, bool exists)
        { var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName; string path = Path.Combine(folder, "Game.exe"); if (exists) File.WriteAllText(path, "fixture"); return path; }
        var today = new DateTimeOffset(DateTime.Today.AddHours(14).AddMinutes(2));
        store.Started(Game("とある魔術で学園天国", true), "とある魔術で学園天国", null, today.AddDays(-4));
        store.Started(Game("憧れのあの子の娘は僕の嫁", true), "憧れのあの子の娘は僕の嫁", null, today.AddDays(-1).AddHours(8));
        store.Started(Game("プリンセスサクリファイス", false), "プリンセスサクリファイス　供犠姫フィーナの冒険", "简体中文（RJ124341 汉化版）", today);
        Capture(true, "launcher-zh"); Capture(false, "launcher-en");
    }

    private sealed class Clock : TimeProvider { internal long Now; public override long TimestampFrequency => 1000; public override long GetTimestamp() => Now; }

    [Fact]
    public void CaptureHiddenGameWithExternalLanguageToastAndMissingSource()
    {
        var dir = Destination(); var game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(game)) Assert.Skip("Requires LM_SAMPLE_GAME for the background scene.");
        var root = PathTests.Scratch(); string lang = Path.Combine(root, "tr_test", "translations", "zh-Hans"), logPath = Path.Combine(root, "paths.log");
        PathTests.Export(Directory.CreateDirectory(Path.Combine(root, "synthetic")).FullName, lang, "简体中文（RJ124341 汉化版）");
        var clock = new Clock(); int stage = 0; using var log = File.CreateText(logPath);
        var result = GameApplication.Execute(new(game) { Hidden = true, VirtualTime = true, NoAudio = true, ConsoleLanguage = "zh", Frames = 500, SaveDirectory = Path.Combine(root, "saves"),
            Log = logPath, ForceToasts = true, FeedbackTime = clock, ScreenshotDirectory = dir, FrameDriver = frame =>
            {
                if (stage == 0 && (frame.Presenter.ConfirmTarget() is not { MenuIndex: >= 0 } || frame.Now < 1700)) return;
                var o = frame.Localization;
                switch (stage++)
                {
                    case 0: o.AddTranslation(lang); frame.CaptureName = "paths-toast"; break;
                    case 1:
                        clock.Now += 3100; o.ApplyAction("menu", "on");
                        for (int i = 0; i < 4; i++) o.Update(LocalizationOverlay.EmptyInput with { PressedKeys = [(int)KeyboardKey.Down] }, frame.Now);
                        frame.CaptureName = "paths-f6-zh"; break;
                    case 2: o.PickerLocale.Chinese = false; frame.CaptureName = "paths-f6-en"; break;
                    case 3:
                        Directory.Move(lang, lang + "-away"); o.Update(LocalizationOverlay.EmptyInput, frame.Now + 1100); o.PickerLocale.Chinese = true;
                        Assert.True(Assert.Single(o.Languages).Missing); frame.CaptureName = "paths-f6-missing"; break;
                    default: frame.Stop = true; break;
                }
            } }, new(log));
        Assert.Empty(result.Errors); Assert.Equal(5, stage);
        Assert.All(result.Captures.Where(c => c.Kind == "script"), c => Assert.True(c.TextPixels > 100));
    }
}
