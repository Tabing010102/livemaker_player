using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LiveMaker.Player.Control;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Formats.Image;

namespace LiveMaker.Player.Tests;

[SupportedOSPlatform("windows")]
public sealed class UiSnapshotAgentControlTests
{
    [Fact]
    public void AgentControlWindowProducesOffscreenLanguageEndpointAndEmptySnapshots()
    {
        string? output = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(output)) Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for offscreen PrintWindow snapshots.");
        Directory.CreateDirectory(output);
        Capture(output, chinese: true, http: false, "agent-control-default-zh");
        Capture(output, chinese: false, http: false, "agent-control-default-en");
        Capture(output, chinese: true, http: true, "agent-control-mcp-http-zh");
        Capture(output, chinese: false, http: true, "agent-control-mcp-http-en");
        Capture(output, chinese: true, http: false, "agent-control-empty-zh", empty: true);
    }

    [SupportedOSPlatform("windows")]
    internal static void Capture(string output, bool chinese, bool http, string name, bool empty = false)
    {
        string root = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "feat-agent-control"), "ui-data-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        var options = new GameOptions("synthetic") { Hidden = true, ControlEnabled = true, McpEnabled = http, McpHttpEnabled = http, McpHttpPort = 18745 };
        using var logFile = File.CreateText(Path.Combine(root, "ui.log"));
        var log = new PlayerLog(logFile);
        using var host = new AgentControlHost(options, "synthetic/Game.exe", "Snapshot game", root, log);
        DateTimeOffset now = DateTimeOffset.Now;
        var requests = empty ? Array.Empty<AgentRequestLog>() : new[]
        {
            new AgentRequestLog(now, "CLI", "scene", 1.2, "成功"),
            new AgentRequestLog(now.AddSeconds(1), "MCP-stdio", "lm_click target=回想", 18.4, "成功"),
            new AgentRequestLog(now.AddSeconds(2), "MCP-HTTP", "lm_observe", 2.1, "成功")
        };
        host.SetSnapshotForTesting(new(Environment.ProcessId, "lmplayer-ctl-snapshot", http ? "http://127.0.0.1:18745/mcp" : null,
            true, http, http, http ? 18745 : 0, http, false, requests));
        var queue = new DebugCommandQueue { Locale = new(chinese) };
        using var windows = new Win32DebugWindows(queue, log);
        windows.AttachAgentControl(host);
        Assert.Equal(0, windows.AgentControlHandle);
        windows.OpenAgentControl(host, activate: false);
        nint hwnd = 0;
        var wait = Stopwatch.StartNew();
        while ((hwnd = windows.AgentControlHandle) == 0 && wait.ElapsedMilliseconds < 5000) Thread.Sleep(10);
        Assert.NotEqual(0, hwnd);
        Thread.Sleep(50);
        int[] buttons = [301, 306, 312, 315, 316, 318, 321];
        foreach (int id in buttons) Assert.Equal(0, (long)(GetWindowLongPtrW(GetDlgItem(hwnd, id), -16) & 0xf));
        string statusText = Text(GetDlgItem(hwnd, 300));
        Assert.Contains(http ? (chinese ? "CLI + MCP 已启用" : "CLI + MCP enabled") : (chinese ? "CLI 已启用" : "CLI enabled"), statusText, StringComparison.Ordinal);
        Assert.Equal(chinese ? (http ? "http://127.0.0.1:18745/mcp" : "未启用") : (http ? "http://127.0.0.1:18745/mcp" : "Off"), Text(GetDlgItem(hwnd, 314)));
        Assert.Equal(http, IsWindowEnabled(GetDlgItem(hwnd, 315)));
        Assert.Equal(http, IsWindowEnabled(GetDlgItem(hwnd, 316)));
        Assert.Equal(http, IsWindowEnabled(GetDlgItem(hwnd, 311)));
        nint header = SendMessageW(GetDlgItem(hwnd, 319), 0x101f, 0, 0);
        int columnCount = (int)SendMessageW(header, 0x1200, 0, 0); Assert.Equal(5, columnCount);
        for (int i = 0; i < columnCount; i++)
        {
            nint text = Marshal.AllocHGlobal(256), itemPtr = Marshal.AllocHGlobal(Marshal.SizeOf<HeaderItem>()); try { var item = new HeaderItem { Mask = 2, Text = text, TextMax = 128 }; Marshal.StructureToPtr(item, itemPtr, false); Assert.NotEqual(0, SendMessageW(header, 0x120b, i, itemPtr)); Assert.False(string.IsNullOrWhiteSpace(Marshal.PtrToStringUni(text))); } finally { Marshal.FreeHGlobal(itemPtr); Marshal.FreeHGlobal(text); }
        }
        Thread.Sleep(650); // one refresh tick and the first layout pass
        Assert.True(GetWindowRect(hwnd, out var rect)); Assert.True(rect.Right < 0, "Agent Control must stay off-screen.");
        if (!empty)
        {
            Assert.Equal(now.AddSeconds(2).ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), ListText(GetDlgItem(hwnd, 319), 0, 0));
            SelectRow(GetDlgItem(hwnd, 319), 1);
            host.SetSnapshotForTesting(host.Snapshot() with { AuditSequence = 1 });
            Thread.Sleep(650);
            Assert.Equal(1, (int)SendMessageW(GetDlgItem(hwnd, 319), 0x100c, -1, 2));
        }
        Print(hwnd, rect.Right - rect.Left, rect.Bottom - rect.Top, Path.Combine(output, name + ".png"));
        Assert.True(File.Exists(Path.Combine(output, name + ".png")));
        try { Directory.Delete(root, true); } catch (IOException) { }
    }

    private static void Print(nint hwnd, int width, int height, string path)
    {
        nint dc = GetDC(hwnd), memory = CreateCompatibleDC(dc); var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
        nint bitmap = CreateDibSection(memory, ref info, 0, out var bits, 0, 0), old = SelectObject(memory, bitmap);
        try
        {
            RedrawWindow(hwnd, 0, 0, 0x585); Assert.True(PrintWindow(hwnd, memory, 2)); GdiFlush();
            byte[] pixels = new byte[width * height * 4]; Marshal.Copy(bits, pixels, 0, pixels.Length);
            if (!Painted(pixels, width, height))
            {
                GetClientRect(hwnd, out var client); var origin = new Point(); ClientToScreen(hwnd, ref origin); GetWindowRect(hwnd, out var window);
                var area = new Rect { Left = origin.X - window.Left, Top = origin.Y - window.Top, Right = origin.X - window.Left + client.Right, Bottom = origin.Y - window.Top + client.Bottom };
                int saved = SaveDC(memory); IntersectClipRect(memory, area.Left, area.Top, area.Right, area.Bottom); FillRect(memory, ref area, GetSysColorBrush(5));
                SendMessageW(hwnd, 0x317, memory, 0x1e); RestoreDC(memory, saved); GdiFlush(); Marshal.Copy(bits, pixels, 0, pixels.Length);
            }
            for (int i = 0; i < pixels.Length; i += 4) { (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]); pixels[i + 3] = 255; }
            using var file = File.Create(path); StandardImageCodec.WritePng(new RgbaImage(width, height, pixels), file);
        }
        finally { SelectObject(memory, old); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(hwnd, dc); }
        static bool Painted(byte[] pixels, int width, int height)
        {
            int ink = 0; for (int y = Math.Min(110, height); y < Math.Min(340, height); y++) for (int x = 20; x < Math.Min(150, width); x++)
            { int p = (y * width + x) * 4; if (pixels[p] < 140 && pixels[p + 1] < 140 && pixels[p + 2] < 140) ink++; }
            return ink > 100;
        }
    }

    private static string Text(nint hwnd)
    {
        int length = GetWindowTextLengthW(hwnd); var buffer = new StringBuilder(length + 1);
        GetWindowTextW(hwnd, buffer, buffer.Capacity); return buffer.ToString();
    }

    private static void SelectRow(nint list, int row)
    {
        var state = new ListViewState { Mask = 8, State = 3, StateMask = 3 }; nint pointer = Marshal.AllocHGlobal(Marshal.SizeOf<ListViewState>());
        try { Marshal.StructureToPtr(state, pointer, false); SendMessageW(list, 0x102b, row, pointer); }
        finally { Marshal.FreeHGlobal(pointer); }
    }

    internal static string ListText(nint list, int row, int subItem)
    {
        nint text = Marshal.AllocHGlobal(256), pointer = Marshal.AllocHGlobal(Marshal.SizeOf<ListViewText>());
        try
        {
            var item = new ListViewText { Mask = 1, Item = row, SubItem = subItem, Text = text, TextMax = 128 };
            Marshal.StructureToPtr(item, pointer, false); SendMessageW(list, 0x1073, row, pointer);
            return Marshal.PtrToStringUni(text) ?? "";
        }
        finally { Marshal.FreeHGlobal(pointer); Marshal.FreeHGlobal(text); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int XPels, YPels; public uint Used, Important, Color; }
    [StructLayout(LayoutKind.Sequential)] private struct HeaderItem { public uint Mask; public int Width; public nint Text; public nint Bitmap; public int TextMax; public int Format; public nint Param; public int Image; public int Order; public int Type; public nint Filter; public int State; }
    [StructLayout(LayoutKind.Sequential)] private struct ListViewState { public uint Mask; public int Item; public int SubItem; public uint State; public uint StateMask; }
    [StructLayout(LayoutKind.Sequential)] private struct ListViewText { public uint Mask; public int Item; public int SubItem; public uint State; public uint StateMask; public nint Text; public int TextMax; public int Image; public nint Param; public int Indent; public int GroupId; public uint Columns; public nint ColumnFormat; public int Group; }
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int count);
    [DllImport("user32")] private static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("user32")] private static extern bool RedrawWindow(nint hwnd, nint rect, nint region, uint flags);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref Point point);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int index);
    [DllImport("user32")] private static extern int FillRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32", EntryPoint = "CreateDIBSection")] private static extern nint CreateDibSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] private static extern bool GdiFlush();
    [DllImport("gdi32")] private static extern int SaveDC(nint dc);
    [DllImport("gdi32")] private static extern int RestoreDC(nint dc, int saved);
    [DllImport("gdi32")] private static extern int IntersectClipRect(nint dc, int left, int top, int right, int bottom);
}
