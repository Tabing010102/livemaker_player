using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed partial class UiSnapshotVarsTests
{
    [Fact]
    public void CaptureInspectorSortingSearchAndSnapshotComparisons()
    {
        if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR") is { Length: > 0 } dir) CompareWorkflow(dir);
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for offscreen PrintWindow snapshots.");
    }

    [Fact]
    public void HeaderChoicesNavigationAndNarrowingUseTheRealOffscreenControls()
    {
        if (OperatingSystem.IsWindows()) CompareWorkflow(null); else Assert.Skip("Windows controls");
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeMenuItem { public uint Size, Mask, Type, State, Id; public nint Sub, Checked, Unchecked, Data, Text; public uint Cap; public nint Bitmap; }
    [DllImport("user32")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32")] private static extern bool GetMenuItemInfoW(nint menu, uint item, bool byPosition, ref NativeMenuItem info);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetMenuStringW(nint menu, uint item, StringBuilder text, int cap, uint flags);
    [DllImport("user32")] private static extern nint GetNextDlgTabItem(nint parent, nint h, bool previous);
    private sealed record SortEntry(string Text, bool Enabled, bool Radio);

    [SupportedOSPlatform("windows")]
    private static void CompareWorkflow(string? directory)
    {
        List<SortEntry> items = []; string? choose = null; var menuText = new StringBuilder();
        int Inspect(nint menu)
        {
            // The production code has appended the actual items and applied the radio/check states.
            // Inspect synchronously on the STA instead of invoking a screen-clamped native popup.
            int selected = 0; items.Clear();
            for (int i = 0; i < GetMenuItemCount(menu); i++)
            {
                var info = new NativeMenuItem { Size = (uint)Marshal.SizeOf<NativeMenuItem>(), Mask = 0x103 };
                GetMenuItemInfoW(menu, (uint)i, true, ref info); var text = new StringBuilder(512); GetMenuStringW(menu, (uint)i, text, text.Capacity, 0x400);
                string caption = (info.Type & 0x800) != 0 ? "───" : text.ToString(); bool enabled = (info.State & 3) == 0;
                items.Add(new(caption, enabled, (info.Type & 0x200) != 0 && (info.State & 8) != 0));
                if (enabled && caption == choose) selected = (int)info.Id;
            }
            return selected;
        }

        using var f = new InspectorFixture(Inspect); var gold = f.Add("旅の予算", OperandType.Integer, 300);
        var day = f.Add("旅費2", OperandType.Integer, 120); f.Add("旅費10", OperandType.Integer, 18); f.Add("旅費1", OperandType.Integer, 15);
        f.Add("旅の倍率", OperandType.Float, 1.25); f.Add("旅券", OperandType.Boolean, true); f.Add("旅から帰還", OperandType.Boolean, false);
        f.Add("旅先10", OperandType.String, "街10"); f.Add("旅先2", OperandType.String, "街2");
        var hp = f.Add("旅仲間HP", OperandType.Integer, 0); hp.Replace([150, 25, 130, 18, 180]);
        f.Vm.Expressions.Database.Create("旅の支出", false); var t = f.Vm.Expressions.Database.Active!;
        t.AddField("品名", OperandType.String, 30); t.AddField("金額", OperandType.Integer, 0);
        t.Insert(["宿屋", 16], f.Vm.Expressions.Bytes); t.Insert(["道具", 46], f.Vm.Expressions.Bytes);
        f.Open(); var list = f.H(217); nint header = SendMessageW(list, 0x101f, 0, 0);
        SetWindowPos(f.Window, 0, -20000, 0, 1240, 680, 0x14);
        void Combo(int id, int value) { SendMessageW(f.H(id), 0x14e, value, 0); f.Cmd(id, 1); }
        void Category(int index) { SendMessageW(f.H(210), 0x186, index, 0); f.Cmd(210, 1); }
        void Count(int n) => f.Wait(() => SendMessageW(list, 0x1004, 0, 0) == n);
        void Detail(string address) => f.Wait(() => f.Label(218).StartsWith(address + " ·", StringComparison.Ordinal));
        void Menu(string? pick = null, string? section = null)
        {
            choose = pick; SendMessageW(header, 0x205, 0, (8 << 16) | 12); // right button up on the actual header, never desktop input
            Assert.NotEmpty(items); if (pick is not null) Assert.Contains(items, e => e.Enabled && e.Text == pick);
            if (section is null) return;
            menuText.AppendLine("[" + section + "]"); foreach (var e in items) menuText.AppendLine((e.Radio ? "● " : e.Enabled ? "  " : "[disabled] ") + e.Text); menuText.AppendLine();
        }
        int Arrow(int col) { var h = new Heading { Mask = 4 }; GetHeading(header, 0x120b, col, ref h); return h.Format & 0x600; }
        void Sorted(int col, bool down = false) => f.Wait(() => Arrow(col) == (down ? 0x200 : 0x400));
        string HeaderCaption(int col)
        {
            var text = Marshal.AllocHGlobal(512);
            try { var h = new Heading { Mask = 2, Text = text, Cap = 256 }; return GetHeading(header, 0x120b, col, ref h) == 0 ? "" : Marshal.PtrToStringUni(text)!; }
            finally { Marshal.FreeHGlobal(text); }
        }
        void Shot(string name)
        {
            if (directory is null) return; Directory.CreateDirectory(directory);
            Assert.True(GetWindowRect(f.Window, out var r)); Assert.True(r.Right < 0); Assert.NotEqual(f.Window, GetForegroundWindow());
            Print(f.Window, r.Right - r.Left, r.Bottom - r.Top, Path.Combine(directory, "vars3-" + name + ".png"));
        }

        Assert.Equal("未记录", f.Label(241)); Assert.False(IsWindowEnabled(f.H(245))); Assert.Equal(0, SendMessageW(f.H(245), 0x147, 0, 0));
        Combo(204, (int)VarMatch.Name); f.Search("旅"); Count(11); Menu(section: "zh · 根视图 · 默认"); Assert.Contains(new("升序", false, false), items);
        Menu("按“类型”排序"); Sorted(2); Shot("sort-type"); Menu(section: "zh · 根视图 · 类型"); Assert.Contains(new("按“类型”排序", true, true), items);
        Menu("按“值”排序"); Sorted(3); Menu("降序"); Sorted(3, true); Shot("sort-value-desc");
        Category(1); f.Wait(() => f.Label(212) == "全局"); Count(10); Sorted(3, true); Assert.Equal("旅", f.Label(202));
        Combo(204, (int)VarMatch.Value); f.Search(">100"); Count(5); f.Row(1); Detail("global:旅仲間HP[4]"); Shot("numeric");
        f.Key(13); f.Wait(() => f.Label(213).Contains("旅仲間HP", StringComparison.Ordinal)); Count(3); Sorted(1, true); Detail("global:旅仲間HP[4]");
        Assert.Equal(">100", f.Label(202)); Assert.Equal((int)VarMatch.Value, SendMessageW(f.H(204), 0x147, 0, 0)); Shot("keep-filter");
        f.Search("<130"); Count(2); f.Key(8); f.Wait(() => f.Label(213) == ""); Count(5); Sorted(3, true); Detail("global:旅仲間HP[4]"); Assert.Equal(">100", f.Label(202));

        f.Session.Command("lang en"); f.Wait(() => HeaderCaption(0) == "Name"); f.Search("10..20"); Count(3); Shot("range-en");
        Menu(section: "en · root · value descending"); Assert.Contains(new("Descending", true, true), items);
        // The menu follows dragged display order, not logical subitem IDs.
        int length = (int)SendMessageW(header, 0x1200, 0, 0); var order = Enumerable.Range(0, length).ToArray(); (order[1], order[2]) = (order[2], order[1]);
        ColumnOrder(list, 0x103a, length, order); Menu(); Assert.Equal("Sort by Type", items[1].Text); Assert.Equal("Sort by Category", items[2].Text);
        ColumnOrder(list, 0x103a, length, Enumerable.Range(0, length).ToArray());
        f.Search("旅の支出"); Combo(204, (int)VarMatch.Name); Combo(208, (int)VarType.Table); Category(7); f.Wait(() => f.Label(212) == "Tables"); Detail("table:旅の支出");
        f.Key(13); f.Wait(() => HeaderCaption(1) == "品名 (String)"); Count(2); Assert.Equal("旅の支出", f.Label(202)); Assert.Equal((int)VarType.Table, SendMessageW(f.H(208), 0x147, 0, 0));
        Menu(section: "en · grid · default"); Assert.Contains(new("Descending", false, false), items); Menu("Sort by 金額 (Integer)"); Sorted(2); Menu("Descending"); Sorted(2, true);
        f.Session.Command("lang zh"); f.Wait(() => HeaderCaption(2) == "金額 (整数)"); Menu(section: "zh · 网格 · 金額"); Assert.Contains(new("按“金額 (整数)”排序", true, true), items);
        f.Cmd(215); f.Wait(() => HeaderCaption(1) == "字段"); Count(4); Menu(); Assert.Contains(new("降序", false, false), items); // no field-specific grid column in list mode
        Menu("按“下标”排序"); Sorted(0); Menu("降序"); Sorted(0, true); f.Cmd(214); f.Wait(() => HeaderCaption(2) == "金額 (整数)"); Sorted(0, true);
        f.Cmd(215); f.Wait(() => HeaderCaption(1) == "字段"); Sorted(0, true); f.Key(8); f.Wait(() => f.Label(213) == ""); Sorted(3, true);
        if (directory is not null) File.WriteAllText(Path.Combine(directory, "vars3-header-menu.txt"), menuText.ToString());

        Category(0); Combo(208, (int)VarType.All); f.Search("旅"); Count(11); Menu("默认排序"); f.Wait(() => Arrow(3) == 0);
        f.Cmd(242); f.Wait(() => IsWindowEnabled(f.H(245)) && f.Label(241).Contains('·', StringComparison.Ordinal)); Shot("snapshot-panel");
        Assert.Equal(f.H(242), GetNextDlgTabItem(f.Window, f.H(210), false)); Assert.Equal(f.H(243), GetNextDlgTabItem(f.Window, f.H(242), false));
        Assert.Equal(f.H(245), GetNextDlgTabItem(f.Window, f.H(243), false));
        gold.Set(225); hp.Set(100, 0); hp.Set(90, 2); t.Set("金額", 8, f.Vm.Expressions.Bytes, 0);
        Combo(245, (int)VarCompare.Decreased); Count(4); f.Wait(() => HeaderCaption(4) == "快照值"); Shot("compare-decreased");
        f.Toggle(243); f.Cmd(242); f.Wait(() => f.Label(241).EndsWith("· 4 项", StringComparison.Ordinal)); Count(0);
        gold.Set(200); hp.Set(70, 2); day.Set(10); f.Key(0x74); Count(2); Shot("compare-narrow");
        Combo(245, (int)VarCompare.All); Count(11); f.Toggle(243); f.Add("容量验证", OperandType.Integer, 0).Resize(200_001); f.Cmd(242);
        f.Wait(() => f.Label(234).Contains("快照只记录了前 200,000 个值", StringComparison.Ordinal)); Assert.EndsWith("· 200,000 项", f.Label(241), StringComparison.Ordinal); Shot("snapshot-limit");
    }
}
