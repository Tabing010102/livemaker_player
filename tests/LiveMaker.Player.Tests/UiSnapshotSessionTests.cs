using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;
using LiveMaker.Player.Snapshots;
using static LiveMaker.Player.Tests.UiSnapshotConsoleTests;
using Dialog = LiveMaker.Player.Shell.Win32DebugWindows.SnapshotDialog;

namespace LiveMaker.Player.Tests;

public sealed class UiSnapshotSessionTests
{
    [Fact]
    public void CaptureEmptyAndPopulatedWindowsAndTrackExternalFilesWithoutActivation()
    {
        string? dir = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(dir)) Capture(Directory.CreateDirectory(dir).FullName);
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for the session snapshot window.");
    }

    [SupportedOSPlatform("windows")]
    internal static void Capture(string output, bool darkPreviewOnly = false)
    {
        string root = TestArtifacts.DirectoryFor("snapshot-window/" + Guid.NewGuid().ToString("N"));
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName, save = Path.Combine(root, "saves");
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        var selection = new SnapshotSelection(new(null, null, 100), []);
        var assets = new SnapshotAssets(new(game) { MidiBank = "none" }, files, new());
        var identity = assets.Measure(selection.Locale, []);
        using var store = new SnapshotCommands(save, assets, () => selection, () => UiText.SnapWhyInput, () => true,
            () => throw new InvalidOperationException(), (_, _) => throw new InvalidOperationException(), _ => { });
        var port = new DebugCommandQueue { Locale = new(true) }; var log = new PlayerLog();
        using var vm = new LmVm(new MemoryScriptSource()); using var windows = new Win32DebugWindows(port, log);
        using var session = new DebugSession(vm, port, log) { Snapshots = store, OpenSnapshots = (path, reply) => windows.OpenSnapshots(path, reply, activate: false) };

        void Until(Func<bool> ready, string goal)
        {
            var timer = Stopwatch.StartNew();
            do { session.RunPending(); if (ready()) return; Thread.Sleep(10); } while (timer.ElapsedMilliseconds < 5000);
            Assert.Fail("Snapshot window did not show " + goal);
        }
        void Run(string command)
        {
            var reply = port.Submit(command); Until(() => reply.IsCompleted, command); Assert.True(reply.Result.Success, reply.Result.Text);
        }
        Run("snapshot"); var hwnd = windows.SnapshotHandle; Assert.NotEqual(0, hwnd);
        nint H(int id) => GetDlgItem(hwnd, id);
        nint list = H(Dialog.ListId); bool Enabled(int id) => IsWindowEnabled(H(id));
        void Shot(string name, bool hasPreview = false)
        {
            if (darkPreviewOnly && name != "zh") return;
            Assert.True(GetWindowRect(hwnd, out var bounds) && bounds.Right < 0); Assert.NotEqual(hwnd, GetForegroundWindow());
            var header = SendMessageW(list, 0x101f, 0, 0);
            Assert.Equal(port.Locale.Chinese ? ["保存时间", "画面文字", "状态"] : new[] { "Saved", "Text", "Status" },
                Enumerable.Range(0, 3).Select(i => UiSnapshotVarNamesTests.Header(header, i)));
            string stem = (darkPreviewOnly ? "dark-snapshot-" : "snapshot-") + name;
            UiSnapshotFontDialogTests.Capture(hwnd, output, stem);
            // Count the two horizontal bands in the painted HWND. Aspect ratio, vertical order and
            // red/blue channel order are independently visible; an empty preview contains neither.
            var png = StandardImageCodec.Decode(File.ReadAllBytes(Path.Combine(output, stem + ".png")));
            (int Width, int First, int Last) Band(byte r, byte g, byte b)
            {
                int width = 0, first = -1, last = -1;
                for (int y = 0; y < png.Height; y++)
                {
                    int count = 0;
                    for (int x = png.Width * 2 / 3; x < png.Width; x++)
                    {
                        int i = (png.Width * y + x) * 4;
                        if (png.Pixels[i] == r && png.Pixels[i + 1] == g && png.Pixels[i + 2] == b) count++;
                    }
                    if (count == 0) continue;
                    if (first == -1) first = y; last = y; width = Math.Max(width, count);
                }
                return (width, first, last);
            }
            var sky = Band(56, 118, 184); var land = Band(36, 90, 73);
            if (hasPreview)
            {
                Assert.True(sky.Width > 32 && sky.Last < land.First); Assert.Equal(sky.Width, land.Width);
                Assert.InRange(Math.Abs(sky.Width - (land.Last - sky.First + 1) * 16d / 9), 0, 2);
            }
            else Assert.Equal((0, 0), (sky.Width, land.Width));
        }
        void Select(int i)
        {
            PostMessageW(list, 0x100, 0x24, 1); // Home, then Down without changing desktop focus
            for (int n = 0; n < i; n++) PostMessageW(list, 0x100, 0x28, 1);
            Until(() => SendMessageW(list, 0x100c, -1, 2) == i, "selected row " + i);
        }
        int Count() => (int)SendMessageW(list, 0x1004, 0, 0);
        string Status() => Text(H(Dialog.StatusId));
        Until(() => Status() == "已打开会话快照。" && IsWindowVisible(hwnd), "opening reply");
        Assert.Equal(0, Count()); Assert.True(Enabled(Dialog.SaveId)); Assert.False(Enabled(Dialog.RestoreId)); Assert.False(Enabled(Dialog.DeleteId));
        Shot("empty-zh"); Run("lang en"); Run("snapshot"); Until(() => Text(hwnd) == "Session Snapshots" && Status() == "Opened Session Snapshots.", "English window");
         Assert.Equal(hwnd, windows.SnapshotHandle); AssertButtonFits(hwnd, Dialog.SaveId); Shot("empty-en");

        var at = new DateTime(2026, 11, 27, 13, 24, 59, DateTimeKind.Local);
        const string id = "20261127-132459", broken = "20261127-122415";
        string dir = Directory.CreateDirectory(store.DirectoryPath).FullName;
        byte[] pixels = new byte[16 * 9 * 4];
        for (int i = 0; i < 16 * 9; i++)
        {
            bool sky = i / 16 < 5;
            pixels[4 * i] = sky ? (byte)56 : (byte)36; pixels[4 * i + 1] = sky ? (byte)118 : (byte)90;
            pixels[4 * i + 2] = sky ? (byte)184 : (byte)73; pixels[4 * i + 3] = 255;
        }
        void Write(string name, DateTime time, string text) => SnapshotFile.Write(Path.Combine(dir, name + ".lmsnap"),
            new(time, text, new RgbaImage(16, 9, pixels), identity), new() { ["slot"] = [1], ["supplement"] = [2], ["runtime"] = [3] });
        Write(id, at, "風が吹いている。"); string badPath = Path.Combine(dir, broken + ".lmsnap");
        File.WriteAllBytes(badPath, [0]); File.SetLastWriteTime(badPath, at.AddHours(-1));
        Until(() => Count() == 2, "external snapshots"); Select(0); Until(() => Enabled(Dialog.RestoreId), "restorable selection");
        Write("before-restore", at.AddMinutes(1), "山の向こうへ。");
        Until(() => Count() == 3 && SendMessageW(list, 0x100c, -1, 2) == 1, "selection retained by ID");
        Assert.Equal("&Save new snapshot", Text(H(Dialog.SaveId))); Shot("en", hasPreview: true);
        Run("lang zh"); Run("snapshot"); Until(() => Text(hwnd) == "会话快照" && Status() == "已打开会话快照。", "Chinese window");
        Assert.Equal("保存新快照(&S)", Text(H(Dialog.SaveId))); Shot("zh", hasPreview: true);
        if (darkPreviewOnly) return;
        PostMessageW(list, 0x100, 13, 1); Until(() => Status() == "无法恢复 20261127-132459：按键或鼠标按钮仍按着。", "exact restore reply");
        Assert.True(Enabled(Dialog.DeleteId)); Select(2); Until(() => Enabled(Dialog.DeleteId) && !Enabled(Dialog.RestoreId), "damaged selection");
        File.Delete(badPath); Until(() => Count() == 2 && !Enabled(Dialog.DeleteId) && !Enabled(Dialog.RestoreId), "external deletion");
        PostMessageW(hwnd, 0x111, Dialog.CloseId, H(Dialog.CloseId)); Until(() => !IsWindowVisible(hwnd), "closed window");
    }

    private static void AssertButtonFits(nint window, int id)
    {
        var hwnd = GetDlgItem(window, id); Assert.True(GetWindowRect(hwnd, out var rect));
        string text = Text(hwnd).Replace("&", "", StringComparison.Ordinal); nint dc = GetDC(hwnd);
        try
        {
            Assert.True(GetTextExtentPoint32W(dc, text, text.Length, out var size));
            Assert.True(rect.Right - rect.Left >= size.X + 20, $"{text} button width {rect.Right - rect.Left} is smaller than measured text {size.X}.");
        }
        finally { ReleaseDC(hwnd, dc); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Point size);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
}
