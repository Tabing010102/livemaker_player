using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed partial class UiSnapshotVarsTests
{
    [Fact]
    public void OffscreenInspectorSearchesEditsNavigatesAndShowsAllLockStates()
    {
        string? output = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(output)) Capture(output);
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for offscreen PrintWindow snapshots.");
    }

    [SupportedOSPlatform("windows")]
    private static void Capture(string output)
    {
        Directory.CreateDirectory(output); string root = TestArtifacts.DirectoryFor("inspector-ui");
        using var fixture = new InspectorTranslationFixture(root);
        using var vm = new LmVm(new MemoryScriptSource()) { Files = fixture.Files };
        var store = vm.Expressions.Variables;
        LmVariable Add(string n, OperandType type, LmValue initial, VariableScope scope = VariableScope.Global) => store.Declare(n, type, scope, () => initial);
        var hp = Add("HP", OperandType.Integer, 80); Add("MaxHP", OperandType.Integer, 190); Add("MP", OperandType.Integer, 35);
        Add("BGM", OperandType.Boolean, true); Add("選択値", OperandType.String, InspectorTranslationFixture.Translated); Add("旅人名", OperandType.String, "旅人");
        Add("EventFlags", OperandType.Boolean, false).Replace([true, false, true, false]); Add("Location", OperandType.String, "神殿の入口");
        Add("MapScale", OperandType.Float, 1.25); Add("Message", OperandType.String, "扉を調べる\r\n前の部屋へ戻る"); Add("PartyHP", OperandType.Integer, 0).Replace([90, 60, 45]);
        Add("セーブ回数", OperandType.Integer, 3, VariableScope.Status); Add("宝箱", OperandType.Boolean, false, VariableScope.Status);
        var local = Add("一時HP", OperandType.Integer, 50, VariableScope.Local);
        for (int i = 0; i < 90; i++) Add("地図" + i.ToString("D2", CultureInfo.InvariantCulture), OperandType.Integer, i + 1);
        var array = Add("地図45A", OperandType.Integer, 0); array.Resize(20, 5);
        for (int i = 0; i < array.Count; i++) array.Set(i % 7 == 0 ? 90 : (i % 11) * 3, i);
        vm.Expressions.Database.Create("得点", false); var t = vm.Expressions.Database.Active!;
        t.AddField("名前", OperandType.String, 30); t.AddField("得点", OperandType.Integer, 4); t.AddField("達成", OperandType.Boolean, 1);
        for (int i = 0; i < 12; i++) t.Insert([new[] { "旅人", "勇者", "商人", "薬師" }[i % 4], i * 30, i % 3 == 0], vm.Expressions.Bytes);
        var port = new DebugCommandQueue { Locale = new(true) }; using var writer = File.CreateText(Path.Combine(root, "inspector.log")); var log = new PlayerLog(writer);
        using var session = new DebugSession(vm, port, log); using var windows = new Win32DebugWindows(port, log);
        var locator = new VariableInspector(vm, port.Locale); windows.OpenInspector(activate: false);
        nint hwnd = 0; nint H(int id) => GetDlgItem(hwnd, id);
        void Wait(Func<bool> condition, string goal)
        {
            var time = Stopwatch.StartNew();
            while (true)
            {
                session.Variables.MaintainLocks(); session.RunPending();
                if (condition()) return;
                if (time.ElapsedMilliseconds > 8000) throw new TimeoutException($"{goal}; detail={Read(H(218))}, status={Read(H(234))}, path={Read(H(213))}, count={Read(H(216))}");
                Thread.Sleep(10);
            }
        }
        Wait(() => (hwnd = windows.InspectorHandle) != 0 && Read(H(218)).Length != 0, "first snapshot");
        nint list = H(217); var module = new StringBuilder(512); GetModuleFileNameW(GetClassLongPtrW(list, -16), module, module.Capacity);
        Assert.True(FileVersionInfo.GetVersionInfo(module.ToString()).FileMajorPart >= 6, "Inspector snapshots need Common Controls v6: " + module);
        void Cmd(nint target, int id, int code = 0) => SendMessageW(hwnd, 0x111, (code << 16) | id, target);
        void Category(int i) { SendMessageW(H(210), 0x186, i, 0); Cmd(H(210), 210, 1); }
        void Select(int row, string address)
        {
            SendMessageW(list, 0x1013, row, 0); // LVM_ENSUREVISIBLE, then select the real owner-data item
            var state = new ItemState { StateMask = 3 }; SendState(list, 0x102b, -1, ref state); state.State = 3; SendState(list, 0x102b, row, ref state);
            Wait(() => Read(H(218)).StartsWith(address + " ·", StringComparison.Ordinal), "select " + address);
        }
        void RootRow(string address)
        {
            var found = locator.Browse(new(new(), 0, 0, true, address)); Assert.True(found.Located >= 0, address); Select(found.Located, address);
        }
        void Key(int vk) => PostMessageW(list, 0x100, (nuint)vk, 0);
         void Shot(string name)
         {
             Assert.True(GetWindowRect(hwnd, out var r)); Assert.True(r.Right < 0, "Inspector must stay off-screen.");
             Print(hwnd, r.Right - r.Left, r.Bottom - r.Top, Path.Combine(output, name + ".png"));
         }
         void AssertNoHorizontalScroll()
         {
             var info = new ScrollInfo { Size = (uint)Marshal.SizeOf<ScrollInfo>(), Mask = 0x17 };
             Assert.True(GetScrollInfo(list, 0, ref info));
             Assert.True(info.Max <= info.Page, $"Root inspector has a horizontal scroll range: max={info.Max}, page={info.Page}.");
         }
         RootRow("global:HP"); SetWindowTextW(H(221), "90"); Cmd(H(221), 221, 5); Cmd(H(231), 231);
         Wait(() => hp.Get().AsInt() == 90 && Read(H(234)).StartsWith('✓') && Read(H(221)) == "90", "apply HP"); AssertNoHorizontalScroll(); Shot("vars-root-zh");
         session.Command("lang en"); Wait(() => Read(H(218)).EndsWith("Global variable", StringComparison.Ordinal), "English controls"); AssertNoHorizontalScroll(); Shot("vars-en");
        session.Command("lang zh"); Wait(() => Read(H(218)).EndsWith("全局变量", StringComparison.Ordinal), "Chinese controls");
        SendMessageW(H(204), 0x14e, 2, 0); Cmd(H(204), 204, 1); SetWindowTextW(H(202), "90");
        var query = new BrowserQuery(Search: "90", Match: VarMatch.Value); int hits = locator.Browse(new(query, 0, 0)).Total;
        Wait(() => SendMessageW(list, 0x1004, 0, 0) == hits, "numeric results"); Select(locator.Browse(new(query, 0, 0, Locate: "global:地図45A[1,2]")).Located, "global:地図45A[1,2]"); Shot("vars-search-value");
        SetWindowTextW(H(202), ""); SendMessageW(H(204), 0x14e, 0, 0); Cmd(H(204), 204, 1);
        var roots = locator.Browse(new(new(), 0, 0)); Wait(() => SendMessageW(list, 0x1004, 0, 0) == roots.Total, "root again");
        RootRow("global:地図45A"); int top = (int)SendMessageW(list, 0x1027, 0, 0); Assert.True(top > 15);
        Key(13); Wait(() => Read(H(213)).Contains("地図45A", StringComparison.Ordinal), "array grid"); Select(3, "global:地図45A[3,0]"); Key(0x27);
        Wait(() => Read(H(218)).StartsWith("global:地図45A[3,1]", StringComparison.Ordinal), "current grid cell"); Shot("vars-grid-array");
        Key(8); Wait(() => Read(H(213)) == "" && Read(H(218)).StartsWith("global:地図45A ·", StringComparison.Ordinal), "restore address");
        Assert.Equal(top, (int)SendMessageW(list, 0x1027, 0, 0)); Shot("vars-back-restored");
        Category(7); Wait(() => Read(H(218)).StartsWith("table:得点 ·", StringComparison.Ordinal), "tables category"); Key(13);
        Wait(() => Read(H(213)).Contains("得点", StringComparison.Ordinal), "table grid"); Select(3, "table:得点[3,0]"); Key(0x27); Wait(() => Read(H(218)).StartsWith("table:得点[3,1]", StringComparison.Ordinal), "score field"); Shot("vars-grid-table");
        Assert.True(session.Command("lock HP 90").Success); hp.Set(80); Assert.True(session.Command("lock @TextDelay 40").Success);
        Assert.True(session.Command("lock local:0:一時HP").Success); Assert.Equal(50, local.Get().AsInt()); store.ReturnFrom(0);
        SetWindowPos(hwnd, 0, -20000, 0, 1220, 680, 0x14); Category(9); Wait(() => Read(H(212)) == "已锁定" && SendMessageW(list, 0x1004, 0, 0) == 3, "locks category");
        Select(2, "system:@TextDelay"); Shot("vars-locked");
        Category(0); session.Variables.Package = fixture.Translations.Package;
        Wait(() => IsWindowEnabled(H(206)) && !Read(H(234)).Contains("索引", StringComparison.Ordinal) && Read(H(212)) == "全部变量", "translation index");
        SetWindowTextW(H(202), "看看神殿"); Wait(() => Read(H(218)).StartsWith("global:選択値 ·", StringComparison.Ordinal) && IsWindowEnabled(H(229)), "translated string");
        Shot("vars-translation"); Cmd(H(229), 229); Assert.Equal(InspectorTranslationFixture.Source, Read(H(223))); Shot("vars-string-editor");
        var textVar = store.Find("選択値")!.Variable; textVar.Set("門"); Wait(() => Read(H(219)).Contains('門', StringComparison.Ordinal), "conflicting live value"); Assert.Equal(InspectorTranslationFixture.Source, Read(H(223)));
        SetWindowTextW(H(202), "BGM"); Wait(() => Read(H(218)).StartsWith("global:BGM ·", StringComparison.Ordinal), "boolean editor"); Shot("vars-bool-editor");
        SetWindowTextW(H(202), ""); Category(10); Wait(() => Read(H(212)) == "最近变化" && Read(H(216)) != "共 0 项", "recent changes"); Shot("vars-recent");
        using var menus = File.CreateText(Path.Combine(output, "vars-menus.txt"));
        foreach (var locale in new[] { new ConsoleLocale(true), new ConsoleLocale(false) })
        {
            menus.WriteLine($"[{locale.Code}] {locale[UiText.VarLocked]} · system:@TextDelay");
            foreach (var (_, label, enabled) in Win32DebugWindows.InspectorMenu(true, true, false, true)) menus.WriteLine(label is { } k ? $"{(enabled ? "enabled " : "disabled")}  {locale[k]}" : "---");
            var options = session.Variables.Browse(new(new(), 0, 0, Locate: "global:選択値")).Options;
            menus.WriteLine(locale[UiText.VarHistory]); foreach (var option in options) menus.WriteLine("  " + option);
        }
        locator.Close();
    }

    private static string Read(nint h)
    {
        if (h == 0) return "";
        var buffer = new StringBuilder(4096); SendString(h, 0xd, buffer.Capacity, buffer); return buffer.ToString();
    }
    private static void Print(nint hwnd, int w, int h, string path)
    {
        nint dc = GetDC(hwnd), memory = CreateCompatibleDC(dc); var info = new BitmapInfo { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
        nint bitmap = CreateDIBSection(memory, ref info, 0, out var bits, 0, 0), old = SelectObject(memory, bitmap);
        try
        {
            RedrawWindow(hwnd, 0, 0, 0x585); // invalidate frame/children and update now, without activation
            Assert.True(PrintWindow(hwnd, memory, 2)); GdiFlush(); var pixels = new byte[w * h * 4]; Marshal.Copy(bits, pixels, 0, pixels.Length);
            if (!Painted())
            {
                // DWM can return a blank cached client for a completely off-monitor HWND. Keep
                // PrintWindow's nonclient frame and ask the same HWND/children for a synchronous GDI print.
                GetWindowRect(hwnd, out var window); GetClientRect(hwnd, out var client); var origin = new Point(); ClientToScreen(hwnd, ref origin);
                var area = new Rect { Left = origin.X - window.Left, Top = origin.Y - window.Top, Right = origin.X - window.Left + client.Right, Bottom = origin.Y - window.Top + client.Bottom };
                int saved = SaveDC(memory); IntersectClipRect(memory, area.Left, area.Top, area.Right, area.Bottom); FillRect(memory, ref area, GetSysColorBrush(15));
                SendMessageW(hwnd, 0x317, memory, 0x1e); RestoreDC(memory, saved); GdiFlush(); Marshal.Copy(bits, pixels, 0, pixels.Length);
            }
            Assert.True(Painted(), "Offscreen client did not paint its category labels.");
            for (int i = 0; i < pixels.Length; i += 4) { (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]); pixels[i + 3] = 255; }
            using var file = File.Create(path); StandardImageCodec.WritePng(new RgbaImage(w, h, pixels), file);
            bool Painted()
            {
                int ink = 0; for (int y = 110; y < 340; y++) for (int x = 20; x < 150; x++)
                { int p = (y * w + x) * 4; if (pixels[p] < 140 && pixels[p + 1] < 140 && pixels[p + 2] < 140) ink++; }
                return ink > 100;
            }
        }
        finally { SelectObject(memory, old); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(hwnd, dc); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct ItemState { public uint Mask; public int Item, Sub; public uint State, StateMask; public nint Text; public int Cap, Image; public nint Param; public int Indent, Group; public uint Count; public nint Columns, Formats; public int GroupIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int XPels, YPels; public uint Used, Important, Color; }
    [StructLayout(LayoutKind.Sequential)] private struct ScrollInfo { public uint Size, Mask; public int Min, Max; public uint Page; public int Position, Track; }
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern bool GetScrollInfo(nint hwnd, int bar, ref ScrollInfo info);
    [DllImport("user32")] private static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref Point p);
    [DllImport("user32")] private static extern nint GetClassLongPtrW(nint hwnd, int index);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileNameW(nint module, StringBuilder path, int max);
    [DllImport("user32")] private static extern int FillRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int color);
    [DllImport("user32")] private static extern bool RedrawWindow(nint hwnd, nint rect, nint region, uint flags);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32", EntryPoint = "SendMessageW")] private static extern nint SendState(nint hwnd, uint msg, nint w, ref ItemState state);
    [DllImport("user32", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] private static extern nint SendString(nint hwnd, uint msg, nint w, StringBuilder buffer);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string text);
    [DllImport("user32")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool GdiFlush();
    [DllImport("gdi32")] private static extern int SaveDC(nint dc);
    [DllImport("gdi32")] private static extern bool RestoreDC(nint dc, int saved);
    [DllImport("gdi32")] private static extern int IntersectClipRect(nint dc, int left, int top, int right, int bottom);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
}
