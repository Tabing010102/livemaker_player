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

[Collection("Player paths")]
public sealed class UiSnapshotSessionTests
{
    [Fact]
    public void CaptureEmptyAndPopulatedWindowsAndTrackExternalFilesWithoutActivation()
    {
        string? dir = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(dir))
        {
            using var theme = new ThemeScope(UiThemeMode.Light);
            Capture(Directory.CreateDirectory(dir).FullName);
        }
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for the session snapshot window.");
    }

    [SupportedOSPlatform("windows")]
    internal static void Capture(string output, bool darkPreviewOnly = false)
    {
        string root = TestArtifacts.DirectoryFor("snapshot-window/" + Guid.NewGuid().ToString("N"));
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName, save = Path.Combine(root, "saves");
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        var selection = new SnapshotSelection(new(null, null, 100), []);
        var assets = new SnapshotAssets(new(game) { MidiBank = "none" }, () => files, new());
        var identity = assets.Measure(selection.Locale, []);
        int restoreChecks = 0;
        using var store = new SnapshotCommands(save, assets, () => selection, _ => { restoreChecks++; return UiText.SnapWhyInput; }, () => true,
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
        nint list = H(Dialog.ListId), filter = H(Dialog.FilterId), edit = H(Dialog.NoteId);
        bool Enabled(int id) => IsWindowEnabled(H(id));
        string Cell(int row, int column) => UiSnapshotAgentControlTests.ListText(list, row, column);
        int Selected() => (int)SendMessageW(list, 0x100c, -1, 2);
        string Counter() => Text(H(Dialog.CountId));
        void Filter(int index)
        {
            Assert.Equal(index, (int)SendMessageW(filter, 0x14e, index, 0));
            SendMessageW(hwnd, 0x111, 0x10000 | Dialog.FilterId, filter);
        }
        void Shot(string name, bool hasPreview = false)
        {
            if (darkPreviewOnly && name is not ("zh" or "en")) return;
            Assert.True(GetWindowRect(hwnd, out var bounds) && bounds.Right < 0); Assert.NotEqual(hwnd, GetForegroundWindow());
            var header = SendMessageW(list, 0x101f, 0, 0);
            Assert.Equal(port.Locale.Chinese ? ["保存时间", "备注", "画面文字", "状态"] : new[] { "Saved", "Note", "Text", "Status" },
                Enumerable.Range(0, 4).Select(i => UiSnapshotVarNamesTests.Header(header, i)));
            Assert.Equal((nint)Win32Theme.SurfaceBg, SendMessageW(list, 0x1000, 0, 0));
            if (name is "zh" or "en")
            {
                int savedWidth = (int)SendMessageW(list, 0x101d, 0, 0); // LVM_GETCOLUMNWIDTH
                AssertTextFits(list, Cell(0, 0), savedWidth, 12);
                AssertTextFits(list, Cell(1, 0), savedWidth, 12);
                AssertTextFits(list, Cell(3, 3), (int)SendMessageW(list, 0x101d, 3, 0), 12);
            }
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
        Assert.Equal("共 0 项", Counter()); Assert.False(Enabled(Dialog.NoteId)); Assert.False(Enabled(Dialog.SaveNoteId));
        Assert.Equal(200, (int)SendMessageW(edit, 0xd5, 0, 0)); // EM_GETLIMITTEXT
        Shot("empty-zh"); Run("lang en"); Run("snapshot"); Until(() => Text(hwnd) == "Session Snapshots" && Status() == "Opened Session Snapshots.", "English window");
        Assert.Equal(hwnd, windows.SnapshotHandle); Assert.Equal("0 snapshots", Counter());
        AssertButtonFits(hwnd, Dialog.SaveId); AssertButtonFits(hwnd, Dialog.SaveNoteId); Shot("empty-en");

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
        void Write(string name, DateTime time, string text, string? note = null, string? kind = null) => SnapshotFile.Write(Path.Combine(dir, name + ".lmsnap"),
            new(time, text, new RgbaImage(16, 9, pixels), identity, note, kind), new() { ["slot"] = [1], ["supplement"] = [2], ["runtime"] = [3] });
        Write(id, at, "風が吹いている。", "进线前"); string badPath = Path.Combine(dir, broken + ".lmsnap");
        File.WriteAllBytes(badPath, [0]); File.SetLastWriteTime(badPath, at.AddHours(-1));
        Until(() => Count() == 2, "external snapshots"); Select(0); Until(() => Enabled(Dialog.RestoreId), "restorable selection");
        Write("before-restore", at.AddMinutes(1), "山の向こうへ。", kind: "restore");
        Write("before-restart", at.AddMinutes(2), "星が見える。", kind: "restart");
        Until(() => Count() == 4 && Selected() == 2 && Text(edit) == "进线前", "selection retained by ID");
        Assert.True(Enabled(Dialog.NoteId)); Assert.False(Enabled(Dialog.SaveNoteId));
        Assert.Equal("4 snapshots", Counter()); Assert.Equal("进线前", Cell(2, 1)); Assert.Equal("風が吹いている。", Cell(2, 2));
        Assert.Equal("the file is damaged", Cell(3, 3));
        Assert.Equal("&Save new snapshot", Text(H(Dialog.SaveId))); Shot("en", hasPreview: true);
        Run("lang zh"); Run("snapshot"); Until(() => Text(hwnd) == "会话快照" && Status() == "已打开会话快照。", "Chinese window");
        Assert.Equal("保存新快照(&S)", Text(H(Dialog.SaveId))); Shot("zh", hasPreview: true);
        Filter(2); Assert.Equal(2, Count()); Assert.Equal("显示 2 / 4 项", Counter());
        Assert.Equal(-1, Selected()); Assert.False(Enabled(Dialog.NoteId)); Assert.Equal("", Text(edit));
        Assert.EndsWith("（重启前自动保存）", Cell(0, 0), StringComparison.Ordinal);
        Assert.EndsWith("（恢复前自动保存）", Cell(1, 0), StringComparison.Ordinal);
        Select(0); Shot("filter-auto-zh", hasPreview: true);
        Filter(0); Assert.Equal(0, Selected()); Assert.Equal(4, Count());
        Select(2); Filter(1); Assert.Equal(0, Selected()); Assert.Equal(2, Count()); Assert.Equal("进线前", Text(edit));
        SetWindowTextW(edit, "  进线前  "); Assert.False(Enabled(Dialog.SaveNoteId));
        SetWindowTextW(edit, "临时草稿"); Assert.True(Enabled(Dialog.SaveNoteId));
        Run("lang en"); Until(() => Counter() == "Showing 2 of 4", "translated filter");
        Assert.Equal(1, (int)SendMessageW(filter, 0x147, 0, 0)); Assert.Equal("临时草稿", Text(edit));
        if (darkPreviewOnly)
        {
            foreach (var mode in new[] { UiThemeMode.Light, UiThemeMode.Dark })
            {
                UiTheme.Set(mode);
                Until(() => SendMessageW(list, 0x1000, 0, 0) == (nint)Win32Theme.SurfaceBg, "theme switch");
                Assert.Equal("临时草稿", Text(edit)); Assert.True(Enabled(Dialog.SaveNoteId));
            }
            return;
        }
        string manualPath = Path.Combine(dir, id + ".lmsnap");
        SnapshotFile.RewriteMetadata(manualPath, m => m with { Note = "外部修改" });
        Until(() => Cell(0, 1) == "外部修改", "external note change");
        Assert.Equal("临时草稿", Text(edit));
        PostMessageW(edit, 0x100, 27, 1); Until(() => Text(edit) == "外部修改" && !Enabled(Dialog.SaveNoteId), "discard draft");
        Assert.True(IsWindowVisible(hwnd));
        PostMessageW(filter, 0x100, 13, 1); PostMessageW(filter, 0x100, 0x2e, 1);
        SetWindowTextW(edit, "x路线 \"A\" \\END"); SendMessageW(edit, 0xb1, 0, 0);
        PostMessageW(edit, 0x100, 0x2e, 1);
        const string savedNote = "路线 \"A\" \\END";
        Until(() => Text(edit) == savedNote && Enabled(Dialog.SaveNoteId), "native Delete in note");
        Assert.True(IsWindowEnabled(hwnd));
        PostMessageW(edit, 0x100, 13, 1);
        Until(() => Status() == $"Saved note for session snapshot {id}." && Cell(0, 1) == savedNote && !Enabled(Dialog.SaveNoteId), "Enter saved note");
        using (var stream = File.OpenRead(manualPath)) Assert.Equal(savedNote, SnapshotFile.ReadHeader(stream).Metadata.Note);
        PostMessageW(edit, 0x100, 13, 1); Run("lang zh"); Until(() => Counter() == "显示 2 / 4 项", "Chinese manual filter");
        Assert.Equal(0, restoreChecks); Assert.Equal(savedNote, Text(edit));
        SetWindowTextW(edit, "  "); SendMessageW(hwnd, 0x111, Dialog.SaveNoteId, H(Dialog.SaveNoteId));
        Until(() => Status() == $"已清除快照 {id} 的备注。" && Text(edit) == "" && Cell(0, 1) == "", "clear note button");
        Filter(0); Assert.Equal(2, Selected());
        PostMessageW(list, 0x100, 13, 1); Until(() => Status() == "无法恢复 20261127-132459：按键或鼠标按钮仍按着。", "exact restore reply");
        Assert.Equal(1, restoreChecks); Assert.True(Enabled(Dialog.DeleteId));
        Select(3); Until(() => Enabled(Dialog.DeleteId) && !Enabled(Dialog.RestoreId), "damaged selection");
        Assert.False(Enabled(Dialog.NoteId)); Assert.False(Enabled(Dialog.SaveNoteId));
        File.Delete(badPath); Until(() => Count() == 3 && !Enabled(Dialog.DeleteId) && !Enabled(Dialog.RestoreId), "external deletion");
        PostMessageW(filter, 0x100, 27, 1); Until(() => !IsWindowVisible(hwnd), "closed window");
    }

    private static void AssertButtonFits(nint window, int id)
    {
        var hwnd = GetDlgItem(window, id); Assert.True(GetWindowRect(hwnd, out var rect));
        AssertTextFits(hwnd, Text(hwnd).Replace("&", "", StringComparison.Ordinal), rect.Right - rect.Left, 20);
    }
    private static void AssertTextFits(nint hwnd, string text, int width, int padding)
    {
        Assert.NotEmpty(text);
        nint dc = GetDC(hwnd), old = SelectObject(dc, SendMessageW(hwnd, 0x31, 0, 0)); // WM_GETFONT
        try
        {
            Assert.True(GetTextExtentPoint32W(dc, text, text.Length, out var size));
            int required = size.X + (int)Math.Round(padding * GetDpiForWindow(hwnd) / 96d);
            Assert.True(width >= required, $"'{text}' needs {required}px including padding, got {width}px.");
        }
        finally { SelectObject(dc, old); ReleaseDC(hwnd, dc); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Point size);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string text);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
}
