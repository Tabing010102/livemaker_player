using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;
using static LiveMaker.Player.Tests.DarkThemeTests;
using static LiveMaker.Player.Tests.UiSnapshotConsoleTests;
using Dialog = LiveMaker.Player.Shell.Win32DebugWindows.AudioDialog;

namespace LiveMaker.Player.Tests;

[Collection("Player paths"), SupportedOSPlatform("windows")]
public sealed class UiSnapshotAudioDialogTests
{
    [Fact]
    public void LiveSliderAndMenusStayInSyncAcrossLanguagesAndThemesWithoutActivation()
    {
        var destination = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(destination)) Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for the audio dialog.");
        string dir = Directory.CreateDirectory(destination).FullName, root = PerformanceSettingsTests.Scratch();
        using var theme = new ThemeScope(UiThemeMode.Light);
        var settings = PerformanceSettingsTests.Load(root);
        using var mixer = new AudioMixer(); settings.MasterAudio.Rebind(mixer);
        using var recording = new PerformanceRecording(root, () => "audio", () => default, () => [], TimeProvider.System);
        var performance = new PerformanceCommands(settings, recording, () => [], _ => { }, () => 1, false, () => { });
        var port = new DebugCommandQueue { Locale = new(true) }; var log = new PlayerLog();
        using var vm = new LmVm(new MemoryScriptSource());
        using var session = new DebugSession(vm, port, log) { Player = new P2AudioUxTests.Host(performance) };
        using var windows = new Win32DebugWindows(port, log);
        var submissions = new ConcurrentQueue<(int Volume, bool Commit)>();
        performance.OpenAudioDialog = snapshot => windows.OpenAudioDialog(snapshot with
        {
            SubmitLiveVolume = (n, commit) => { submissions.Enqueue((n, commit)); snapshot.SubmitLiveVolume!(n, commit); }
        }, activate: false);

        void Run(string command)
        {
            var reply = session.Command(command); Assert.True(reply.Success, reply.Text);
        }
        void Until(Func<bool> done, string stage) => Assert.True(SpinWait.SpinUntil(() =>
        {
            session.RunPending(); return done();
        }, TimeSpan.FromSeconds(5)), stage);

        Run("volume 80"); Run("volume edit");
        nint h = windows.AudioHandle, console = windows.ConsoleHandle;
        Until(() => IsWindowVisible(h), "open audio dialog");
        nint slider = GetDlgItem(h, Dialog.SliderId), mute = GetDlgItem(h, Dialog.MuteId), value = GetDlgItem(h, Dialog.ValueId);
        nint reset = GetDlgItem(h, Dialog.ResetId), close = GetDlgItem(h, Dialog.CloseId);
        int Position() => (int)SendMessageW(slider, 0x400, 0, 0);
        bool Muted() => SendMessageW(mute, 0xf0, 0, 0) != 0;
        void Scroll(int pos, int code)
        {
            SendMessageW(slider, 0x405, 1, pos); // TBM_SETPOS followed by the native parent notification
            SendMessageW(h, 0x114, code, slider);
        }
        void Shot(string name, int volume, bool muted)
        {
            SendMessageW(h, Win32Theme.RefreshMessage, 0, 0);
            string caption = muted ? "50%（已静音）" : "80%";
            Until(() => Text(h) == port.Locale[UiText.AudioDialogTitle] && Text(value) == caption && Position() == volume && Muted() == muted, name);
            Assert.True(PathNative.GetWindowRect(h, out var bounds) && bounds.Right < 0);
            Assert.NotEqual(h, GetForegroundWindow()); Assert.True(IsWindowEnabled(slider)); Assert.True(IsWindowEnabled(reset));
            UiSnapshotFontDialogTests.Capture(h, dir, name);
            CheckTrackbar(h, slider, Path.Combine(dir, name + ".png"), name.StartsWith("dark-", StringComparison.Ordinal), muted);
        }
        void Menus()
        {
            var ui = port.Locale;
            string language = ui.Chinese ? "[x] 中文" : "[x] English";
            Until(() => Text(console) == ui[UiText.ConsoleTitle] && MenuText(console, 5).Contains(language, StringComparison.Ordinal), language);
            Assert.NotEqual(console, GetForegroundWindow());
            string path = Path.Combine(dir, "console-menus-" + ui.Code + ".txt");
            DumpMenus(console, ui, path);
            var menu = File.ReadAllLines(path).Select(line => line.Trim()).SkipWhile(line => line != ui.Format(UiText.AudioMenu, 80)).Skip(1).Take(10);
            Assert.Equal(["[ ] " + ui[UiText.AudioSettingsMenu], "[ ] " + ui[UiText.AudioMute] + "\tCtrl+M", "──",
                "[ ] 100%", "[ ] 75%", "[ ] 50%", "[ ] 25%", "[x] [disabled] " + ui.Format(UiText.CCustom, "80%"), "──", "[ ] " + ui[UiText.AudioReset]], menu);
        }

        Assert.Equal(0, SendMessageW(slider, 0x401, 0, 0)); Assert.Equal(100, SendMessageW(slider, 0x402, 0, 0));
        Assert.Equal(1, SendMessageW(slider, 0x418, 0, 0)); Assert.Equal(10, SendMessageW(slider, 0x416, 0, 0));
        windows.ShowConsoleOffscreen(); Until(() => windows.ConsoleVisible, "offscreen F3");
        Shot("audio-dialog-zh", 80, false); Menus();
        Run("volume edit"); Assert.Equal(h, windows.AudioHandle);
        Run("lang en"); Shot("audio-dialog-en", 80, false); Menus();
        Run("theme dark"); Shot("dark-audio-dialog-en", 80, false);
        Run("lang zh"); Shot("dark-audio-dialog-zh", 80, false);
        Run("volume 50"); Run("mute on"); Shot("dark-audio-dialog-muted-zh", 50, true);
        Run("theme light"); Shot("audio-dialog-muted-zh", 50, true);
        Assert.Empty(submissions);

        Scroll(0, 5); Assert.True(Muted()); Assert.Equal("0%（已静音）", Text(value));
        Scroll(62, 5); Assert.False(Muted()); Assert.Equal("62%", Text(value));
        Assert.Equal([(0, false), (62, false)], submissions.ToArray());
        settings.MasterAudio.FlushPendingSave(10);
        Assert.Equal((62, false), (mixer.MasterVolume, mixer.Muted));
        Assert.Equal(50, PerformanceSettingsTests.Load(root).MasterVolume.Value);
        Run("volume 25"); Run("lang en"); Run("theme dark");
        Until(() => Text(h) == "Audio Settings", "language during drag");
        Assert.Equal(62, Position()); Assert.Equal("62%", Text(value));
        Scroll(62, 8); Assert.Equal((62, true), submissions.Last());
        settings.MasterAudio.FlushPendingSave(20); Assert.Equal(62, PerformanceSettingsTests.Load(root).MasterVolume.Value);
        Run("mute"); Until(() => Muted() && Text(value) == "62% (muted)", "external mute");
        SendMessageW(mute, 0xf1, 0, 0); SendMessageW(h, 0x111, Dialog.MuteId, mute);
        Until(() => !mixer.Muted && Text(value) == "62%", "checkbox unmutes");
        SendMessageW(mute, 0xf1, 1, 0); SendMessageW(h, 0x111, Dialog.MuteId, mute);
        Until(() => mixer.Muted && Text(value) == "62% (muted)", "checkbox mutes");
        SendMessageW(h, 0x111, Dialog.ResetId, reset);
        Until(() => Position() == 100 && !Muted() && !IsWindowEnabled(reset), "restore defaults");
        Scroll(90, 2); Assert.Equal((90, false), submissions.Last());
        Scroll(90, 4); Assert.Equal((90, true), submissions.Last());
        settings.MasterAudio.FlushPendingSave(30);
        Run("settings reset"); Until(() => Position() == 100 && !IsWindowEnabled(reset), "settings reset");
        theme.HighContrast = true; Run("theme dark"); SendMessageW(h, Win32Theme.RefreshMessage, 0, 0);
        Assert.False(UiTheme.IsDark); Assert.Equal(100, Position());

        foreach (int action in new[] { 0x10, 0x111, 0x100 })
        {
            Scroll(38, 5); int count = submissions.Count;
            if (action == 0x100) PathNative.PostMessageW(slider, 0x100, 27, 0); // Esc
            else if (action == 0x111) SendMessageW(h, 0x111, Dialog.CloseId, close);
            else SendMessageW(h, 0x10, 0, 0);
            Until(() => !IsWindowVisible(h), "hide during drag");
            Assert.Equal(count + 1, submissions.Count); Assert.Equal((38, true), submissions.Last());
            settings.MasterAudio.FlushPendingSave(40);
            Run("volume edit"); Assert.Equal(h, windows.AudioHandle);
            Until(() => IsWindowVisible(h) && Position() == 38, "reopen with committed volume");
        }
    }

    private static void CheckTrackbar(nint h, nint slider, string path, bool dark, bool muted)
    {
        var image = StandardImageCodec.Decode(File.ReadAllBytes(path));
        Assert.True(PathNative.GetWindowRect(h, out var window)); Assert.True(PathNative.GetWindowRect(slider, out var bar));
        TrackRect(slider, 0x419, 0, out var knob); // TBM_GETTHUMBRECT at the captured volume
        int width = bar.Right - bar.Left, height = bar.Bottom - bar.Top;
        int filled = 0, thumb = 0, border = 0, track = 0, light = 0, darkBackground = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = ((y + bar.Top - window.Top) * image.Width + x + bar.Left - window.Left) * 4;
                int r = image.Pixels[i], g = image.Pixels[i + 1], b = image.Pixels[i + 2];
                int rgb = r << 16 | g << 8 | b;
                bool inThumb = x >= knob.Left && x < knob.Right && y >= knob.Top && y < knob.Bottom;
                if (!dark)
                {
                    // Native accent colours depend on Windows settings. Require both a visible
                    // thumb and a distinct track against the restored light control background.
                    if (rgb == 0x202020) darkBackground++;
                    if (r >= 225 && g >= 225 && b >= 225) light++;
                    else if (inThumb) thumb++;
                    else if (x < knob.Left || x >= knob.Right) track++;
                    continue;
                }
                Assert.NotEqual(0xffffff, rgb);
                // The muted progress and thumb share a colour, but must occupy distinct regions.
                if (x < knob.Left && rgb == (muted ? 0xa0a0a0 : 0x264f78)) filled++;
                if (inThumb && rgb == (muted ? 0xa0a0a0 : 0xcdcdcd)) thumb++;
                if (x >= knob.Right && rgb == 0x2d2d2d) track++;
                if (rgb == 0x444444) border++;
            }
        if (dark)
            Assert.True(filled > 100 && thumb > 30 && border > 100 && track > 30,
                $"{path}: progress={filled}, thumb={thumb}, border={border}, track={track}");
        else
            Assert.True(light > width * height / 2 && darkBackground < width && thumb > 30 && track > width / 2,
                $"{path}: light={light}, dark={darkBackground}, thumb={thumb}, track={track}");
    }

    [DllImport("user32", EntryPoint = "SendMessageW")] private static extern nint TrackRect(nint hwnd, uint msg, nint w, out PathNative.Rect rect);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
}
