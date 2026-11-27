using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;
using static LiveMaker.Player.Tests.UiSnapshotConsoleTests;

namespace LiveMaker.Player.Tests;

public sealed class UiSnapshotVarNamesTests
{
    [Fact]
    public void CaptureTranslatedNameColumnsAndLiteralValueFromTheRunningScript()
    {
        string? output = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(output)) Capture(Directory.CreateDirectory(output).FullName);
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for the offscreen variable-name snapshots.");
    }

    [SupportedOSPlatform("windows")]
    private static void Capture(string output)
    {
        using var f = new VariableNameFixture(TestArtifacts.DirectoryFor("varnames-ui/" + Guid.NewGuid().ToString("N")));
        var port = new DebugCommandQueue { Locale = new(true) }; var log = new PlayerLog();
        using var session = new DebugSession(f.Vm, port, log); session.Variables.Package = f.Translations.Package;
        using var windows = new Win32DebugWindows(port, log); windows.OpenInspector(activate: false);
        nint hwnd = 0; nint H(int id) => GetDlgItem(hwnd, id);
        void Until(Func<bool> ready, string goal)
        {
            var timer = Stopwatch.StartNew();
            do { session.RunPending(); if (ready()) return; Thread.Sleep(10); } while (timer.ElapsedMilliseconds < 8000);
            Assert.Fail($"Inspector did not show {goal}: {Text(H(218))}; {Text(H(234))}");
        }
        Until(() => (hwnd = windows.InspectorHandle) != 0 && Text(H(218)).Length > 0, "first row");
        ResizeOffscreen(hwnd, 1480, 680);
        nint list = H(217), header = SendMessageW(list, 0x101f, 0, 0);
        void Select(string address)
        {
            int index = session.Variables.Browse(new(new(), 0, 0, Locate: address)).Located; Assert.True(index >= 0);
            var state = new ListState { StateMask = 3 }; SendState(list, 0x102b, -1, ref state);
            SendMessageW(list, 0x1013, index, 0); state.State = 3; SendState(list, 0x102b, index, ref state);
            Until(() => Text(H(218)).StartsWith(address + " ·", StringComparison.Ordinal), address);
        }
        void Shot(string name)
        {
            Assert.True(GetWindowRect(hwnd, out var rect) && rect.Right < 0); Assert.NotEqual(hwnd, GetForegroundWindow());
            UiSnapshotFontDialogTests.Capture(hwnd, output, "varnames-" + name);
        }
        Until(() => Header(header, 1) == "译名", "Chinese alias column"); Select("global:仲間2"); Shot("root-zh");
        session.Command("lang en"); Until(() => Header(header, 1) == "Translated name" && Text(H(218)).Contains("Global", StringComparison.Ordinal), "English columns"); Shot("root-en");
        session.Command("lang zh"); Until(() => Header(header, 1) == "译名", "Chinese controls"); Select("global:場所");
        Until(() => Text(H(223)) == VariableNameFixture.To && IsWindowEnabled(H(229)), "translated literal and original action");
        Shot("literal-pair"); SendMessageW(hwnd, 0x111, 229, H(229)); Assert.Equal(VariableNameFixture.From, Text(H(223)));
        SendMessageW(H(210), 0x186, 7, 0); SendMessageW(hwnd, 0x111, (1 << 16) | 210, H(210));
        Until(() => Text(H(218)).StartsWith("table:持ち物 ·", StringComparison.Ordinal), "table selection"); PostMessageW(list, 0x100, 13, 0);
        Until(() => Header(header, 1) == "品名 · 物品名 (字符串)" && Text(H(218)).StartsWith("table:持ち物[", StringComparison.Ordinal), "translated field headers"); Shot("table-grid");
        // List view has a separate alias after the original field, instead of an annotated grid header.
        SendMessageW(hwnd, 0x111, 215, H(215)); Until(() => Header(header, 1) == "字段" && Header(header, 2) == "译名", "field/alias list columns");
    }

    internal static string Header(nint header, int i)
    {
        nint text = Marshal.AllocHGlobal(512);
        try { var item = new HeaderItem { Mask = 2, Text = text, Capacity = 256 }; return SendHeader(header, 0x120b, i, ref item) == 0 ? "" : Marshal.PtrToStringUni(text)!; }
        finally { Marshal.FreeHGlobal(text); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct HeaderItem { public uint Mask; public int Width; public nint Text, Bitmap; public int Capacity, Format; public nint Param; public int Image, Order; public uint Type; public nint Filter; public uint State; }
    [StructLayout(LayoutKind.Sequential)] private struct ListState { public uint Mask; public int Item, Sub; public uint State, StateMask; public nint Text; public int Cap, Image; public nint Param; public int Indent, Group; public uint Count; public nint Columns, Formats; public int GroupIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32", EntryPoint = "SendMessageW")] private static extern nint SendState(nint hwnd, uint msg, nint w, ref ListState state);
    [DllImport("user32", EntryPoint = "SendMessageW")] private static extern nint SendHeader(nint hwnd, uint msg, nint w, ref HeaderItem item);
}
