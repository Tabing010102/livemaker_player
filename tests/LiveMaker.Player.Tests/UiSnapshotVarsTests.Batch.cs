using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed partial class UiSnapshotVarsTests
{
    [Fact]
    public void CaptureBatchInspectorStatesInBothLanguages()
    {
        if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR") is { Length: > 0 } dir) BatchWorkflow(dir);
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for offscreen PrintWindow snapshots.");
    }

    [Fact]
    public void RebindingClosesBatchAndReturnsToAnUnfilteredRootWithoutDrafts()
    {
        if (OperatingSystem.IsWindows()) RebindInspector(); else Assert.Skip("Windows controls");
    }

    [SupportedOSPlatform("windows")]
    private static void RebindInspector()
    {
        using var f = new InspectorFixture();
        f.Add("OldArray", OperandType.Integer, 0).Resize(3); f.Open();
        f.Search("global:OldArray"); f.Wait(() => f.Label(218).StartsWith("global:OldArray ·", StringComparison.Ordinal));
        f.Key(13); f.Wait(() => f.Label(213).Contains("OldArray", StringComparison.Ordinal));
        f.Row(0); f.Wait(() => IsWindowEnabled(f.H(221))); SetWindowTextW(f.H(221), "1234");
        f.Cmd(236); f.Wait(() => f.Windows.BatchHandle != 0 && !IsWindowEnabled(f.Window));
        using var fresh = new LiveMaker.Core.Vm.LmVm(new LiveMaker.Core.Vm.MemoryScriptSource());
        f.Session.Rebind(fresh, new(fresh, new(true)));
        f.Wait(() => f.Windows.BatchHandle == 0 && IsWindowEnabled(f.Window) && f.Label(213) == "" && f.Label(216).Length > 0);
        Assert.Empty(f.Label(202)); Assert.Empty(f.Label(218)); Assert.Empty(f.Label(221));
        foreach (int id in new[] { 211, 231, 236, 237, 238, 245 }) Assert.False(IsWindowEnabled(f.H(id)));
    }

    [Fact]
    public void ModalBatchUsesCurrentValuesAndSurvivesOwnerRefreshes()
    {
        if (OperatingSystem.IsWindows()) BatchWorkflow(null); else Assert.Skip("Windows controls");
    }

    [SupportedOSPlatform("windows")]
    private static void BatchWorkflow(string? directory)
    {
        using var f = new InspectorFixture(); f.Scripts.Add("調査.lsb", new()); f.Vm.Start("調査.lsb", ["旅人", "神殿", "戻る"]);
        var hp = f.Add("HP", OperandType.Integer, 90); f.Add("MaxHP", OperandType.Integer, 190); f.Add("MP", OperandType.Integer, 30);
        f.Add("Flag", OperandType.Boolean, true); f.Add("Name", OperandType.String, "旅人"); f.Add("World", OperandType.Integer, 0).Resize(1_000_000);
        f.Vm.Expressions.Database.Create("得点", false); var table = f.Vm.Expressions.Database.Active!;
        table.AddField("名前", OperandType.String, 30); table.AddField("得点", OperandType.Integer, 4); table.AddField("達成", OperandType.Boolean, 1);
        foreach (var (n, points) in new[] { ("旅人", 90), ("商人", 40), ("勇者", 190), ("薬師", 120) }) table.Insert([n, points, points > 90], f.Vm.Expressions.Bytes);
        var locator = new VariableInspector(f.Vm, new(true)); f.Open();
        void Select(params string[] keys)
        {
            var rows = locator.Browse(new(new(), 0, 0, true)).Rows; f.Row(rows.Locations[keys[0]]);
            foreach (string k in keys.Skip(1)) f.State(rows.Locations[k], 2, 2);
            f.Wait(() => keys.Length > 1 ? f.Label(218).Contains($"已选 {keys.Length} 项", StringComparison.Ordinal) : f.Label(218).StartsWith(keys[0] + " ·", StringComparison.Ordinal));
        }
        nint B(int id) => GetDlgItem(f.Windows.BatchHandle, id);
        void BatchCmd(int id, int code = 0) => SendMessageW(f.Windows.BatchHandle, 0x111, (code << 16) | id, B(id));
        void Batch() { f.Cmd(236); f.Wait(() => f.Windows.BatchHandle != 0 && Read(B(609)).Length != 0); Assert.False(IsWindowEnabled(f.Window)); }
        void Add10() { SendMessageW(B(603), 0x14e, 1, 0); BatchCmd(603, 1); SetWindowTextW(B(605), "10"); f.Wait(() => IsWindowEnabled(B(1))); }
        void Cancel() { PostMessageW(B(605), 0x100, 27, 0); f.Wait(() => f.Windows.BatchHandle == 0 && IsWindowEnabled(f.Window)); }
        void Shot(string name, bool dialog = false)
        {
            if (directory is null) return;
            Directory.CreateDirectory(directory); var hwnd = dialog ? f.Windows.BatchHandle : f.Window;
            Assert.True(GetWindowRect(hwnd, out var r)); Assert.True(r.Right < 0); Assert.NotEqual(hwnd, GetForegroundWindow());
            Print(hwnd, r.Right - r.Left, r.Bottom - r.Top, Path.Combine(directory, "vars2-" + name + ".png"));
        }

        Select("global:HP", "global:MaxHP", "global:Flag", "global:Name", "system:@1Hour");
        Assert.Equal("已选 5 项（整数 2 · 布尔 1 · 字符串 1 · 只读 1）", f.Label(218)); Assert.False(IsWindowEnabled(f.H(221))); Assert.Equal("类型不一致", f.Label(221)); Shot("multi-mixed");
        Batch(); Add10(); Assert.Equal("将修改 2 项，不变 0 项，跳过 3 项", Read(B(609))); AssertHeader(B(608), "地址"); Shot("batch-add", true);
        f.Session.Command("lang en"); f.Wait(() => Read(B(609)) == "2 to change, 0 unchanged, 3 skipped"); Shot("batch-en", true);
        var dialog = f.Windows.BatchHandle; f.Cycles(); Assert.Equal(dialog, f.Windows.BatchHandle); Assert.Equal("10", Read(B(605))); Cancel();
        f.Session.Command("lang zh"); f.Wait(() => f.Label(218).StartsWith("已选", StringComparison.Ordinal));
        Select("global:HP", "global:MaxHP", "global:MP"); Assert.Equal("", f.Label(221)); Assert.True(IsWindowEnabled(f.H(224))); Shot("multi-int");
        Assert.True(f.Session.Command("set MP 37").Success); f.Cmd(227); f.Wait(() => hp.Get().AsInt() == 100 && f.Label(234).Contains("批量修改", StringComparison.Ordinal));
        hp.Set(89); f.Cmd(237); f.Wait(() => f.Label(234).Contains("1 项已被游戏改动", StringComparison.Ordinal) && IsWindowEnabled(f.H(238))); Shot("undo");
        f.Toggle(235); Assert.Equal(0, SendMessageW(f.H(235), 0xf0, 0, 0)); Shot("paused");
        f.Search("table:得点"); f.Wait(() => f.Label(218).StartsWith("table:得点 ·", StringComparison.Ordinal)); f.Key(13); f.Wait(() => f.Label(213).Contains("得点", StringComparison.Ordinal));
        f.Row(0); f.State(2, 2, 2); f.Wait(() => f.Label(218).Contains("已选 2 项", StringComparison.Ordinal)); Batch(); SendMessageW(B(607), 0xf1, 1, 0); BatchCmd(607); Add10();
        Assert.Equal("将修改 2 项，不变 0 项，跳过 4 项", Read(B(609))); Shot("batch-grid", true);
        table.Set("得点", 60, f.Vm.Expressions.Bytes, 0); BatchCmd(1); f.Wait(() => f.Windows.BatchHandle == 0 && table.Records[0][1].AsInt() == 70);
        f.Key(8); f.Wait(() => f.Label(213) == ""); f.Search("global:World"); f.Wait(() => f.Label(218).StartsWith("global:World ·", StringComparison.Ordinal));
        f.Key(13); f.Wait(() => f.Label(216).Contains("1,000,000", StringComparison.Ordinal)); f.State(-1, 2, 2);
        f.Wait(() => f.Label(218).StartsWith("已选 1,000,000 项", StringComparison.Ordinal)); Batch(); Assert.Equal("一次最多修改 200,000 项", Read(B(609))); Assert.False(IsWindowEnabled(B(1))); Shot("batch-limit", true); Cancel();
        f.Key(8); f.Wait(() => f.Label(213) == ""); f.Search("frame:0:@ParamStr"); f.Wait(() => f.Label(218).StartsWith("frame:0:@ParamStr ·", StringComparison.Ordinal));
        f.Key(13); f.Wait(() => f.Label(213).Contains("@ParamStr", StringComparison.Ordinal)); f.Row(1); f.Wait(() => f.Label(218).StartsWith("frame:0:@ParamStr[1]", StringComparison.Ordinal));
        f.Toggle(235); f.Vm.Update(0); f.Wait(() => f.Label(234).Contains("frame:0:@ParamStr 当前不存在", StringComparison.Ordinal)); Shot("parent-missing");
        f.Vm.Start("調査.lsb", ["道", "星", "夜"]); f.Wait(() => f.Label(218).StartsWith("frame:0:@ParamStr[1]", StringComparison.Ordinal)); Assert.Equal("星", f.Label(223));
        if (directory is not null)
        {
            using var file = File.CreateText(Path.Combine(directory, "vars2-context-multi.txt"));
            foreach (var ui in new[] { new ConsoleLocale(true), new ConsoleLocale(false) })
            {
                file.WriteLine("[" + ui.Code + "]");
                foreach (var (id, label, enabled) in Win32DebugWindows.InspectorMenu(true, true, false, false, true))
                    file.WriteLine(label is { } key ? $"{(enabled ? "enabled " : "disabled")} {ui[key]}{(id == 11 ? "\tCtrl+A" : "")}" : "---");
            }
        }
    }

    [Fact, SupportedOSPlatform("windows")]
    public void PausedBrowserReadsOnlyOnDemandAndOnAViewportMiss()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows controls");
        using var f = new InspectorFixture(); var hp = f.Add("HP", OperandType.Integer, 90); f.Add("Map", OperandType.Integer, 0).Resize(1000); f.Open();
        var inspector = f.Session.Variables; f.Toggle(235); f.Cycles(); long reads = inspector.BrowseCalls;
        hp.Set(49); f.Cycles(); Assert.Equal(reads, inspector.BrowseCalls); Assert.Equal("90", f.Label(221));
        f.Key(0x74); f.Wait(() => f.Label(221) == "49");
        SetWindowTextW(f.H(221), "7"); f.Cmd(221, 5); f.Cmd(231); f.Wait(() => hp.Get().AsInt() == 7 && IsWindowEnabled(f.H(237)));
        f.Cmd(232); f.Wait(() => f.Label(232).StartsWith("解锁", StringComparison.Ordinal)); f.Cmd(237); f.Wait(() => IsWindowEnabled(f.H(238)));
        f.Cmd(238); f.Wait(() => !IsWindowEnabled(f.H(238)));
        SendMessageW(f.H(208), 0x14e, (int)VarType.Array, 0); f.Cmd(208, 1); f.Wait(() => f.Label(218).StartsWith("global:Map ·", StringComparison.Ordinal));
        SendMessageW(f.H(210), 0x186, 1, 0); f.Cmd(210, 1); f.Wait(() => f.Label(216) == "共 1 项");
        f.Search("global:Map"); f.Wait(() => f.Label(218).StartsWith("global:Map ·", StringComparison.Ordinal)); f.Key(13); f.Wait(() => f.Label(213).Contains("Map", StringComparison.Ordinal));
        reads = inspector.BrowseCalls; SendMessageW(f.H(217), 0x1013, 800, 0); f.Wait(() => inspector.BrowseCalls > reads);
        SendMessageW(f.Window, 0x10, 0, 0); hp.Set(20); reads = inspector.BrowseCalls; f.Windows.OpenInspector(false); f.Wait(() => inspector.BrowseCalls > reads);
        Assert.Equal(0, SendMessageW(f.H(235), 0xf0, 0, 0));
    }

    [DllImport("user32", EntryPoint = "SendMessageW")] private static extern nint ColumnOrder(nint h, uint msg, nint w, [In, Out] int[] order);
    [Fact, SupportedOSPlatform("windows")]
    public void RecentReorderKeepsEverySelectedAddressFocusScrollAndHeaderGeometry()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows controls");
        using var f = new InspectorFixture(); var hp = f.Add("A", OperandType.Integer, 10); var mp = f.Add("B", OperandType.Integer, 20); var xp = f.Add("C", OperandType.Integer, 30);
        f.Open(); f.Search("global:"); f.Wait(() => f.Label(216) == "共 3 项"); hp.Set(11); mp.Set(21); xp.Set(31); f.Cycles(); SendMessageW(f.H(210), 0x186, 10, 0); f.Cmd(210, 1);
        f.Wait(() => f.Label(218).StartsWith("global:A ·", StringComparison.Ordinal)); var list = f.H(217); f.Row(0); f.State(2, 2, 2); f.Wait(() => f.Label(218).Contains("已选 2", StringComparison.Ordinal));
        SendMessageW(list, 0x101e, 0, 600); int cols = (int)SendMessageW(SendMessageW(list, 0x101f, 0, 0), 0x1200, 0, 0);
        int[] order = Enumerable.Range(0, cols).ToArray(); (order[1], order[2]) = (order[2], order[1]); Assert.NotEqual(0, ColumnOrder(list, 0x103a, cols, order)); SendMessageW(list, 0x1014, 80, 0);
        int x = GetScrollPos(list, 0); nint top = SendMessageW(list, 0x1027, 0, 0); Assert.True(x > 0);
        for (int i = 0; i < 3; i++) { mp.Set(33 + i); f.Cycles(); }
        // B is now first; A remains the focused item, A and C remain selected.
        Assert.Equal(1, SendMessageW(list, 0x100c, -1, 1)); Assert.Equal(1, SendMessageW(list, 0x100c, -1, 2)); Assert.Equal(2, SendMessageW(list, 0x100c, 1, 2));
        Assert.Equal(top, SendMessageW(list, 0x1027, 0, 0)); Assert.Equal(x, GetScrollPos(list, 0)); Assert.Equal(600, SendMessageW(list, 0x101d, 0, 0));
        var retained = new int[cols]; ColumnOrder(list, 0x103b, cols, retained); Assert.Equal(order, retained);
    }
    [DllImport("user32")] private static extern int GetScrollPos(nint h, int bar);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] private struct Heading { public uint Mask; public int Width; public nint Text, Bitmap; public int Cap, Format; public nint Data; public int Image, Order; public uint Type; public nint Filter; public uint State; }
    [DllImport("user32", EntryPoint = "SendMessageW")] private static extern nint GetHeading(nint h, uint msg, nint w, ref Heading heading);
    private static void AssertHeader(nint list, string caption)
    {
        var text = Marshal.AllocHGlobal(256);
        try
        {
            var h = new Heading { Mask = 2 | 4, Text = text, Cap = 128 }; Assert.NotEqual(0, GetHeading(SendMessageW(list, 0x101f, 0, 0), 0x120b, 0, ref h));
            Assert.Equal(caption, Marshal.PtrToStringUni(text)); Assert.NotEqual(0, h.Format & 0x4000); // HDF_STRING must actually paint.
        }
        finally { Marshal.FreeHGlobal(text); }
    }
}
