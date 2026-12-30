using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed partial class UiSnapshotVarsTests
{
    [SupportedOSPlatform("windows")]
    internal sealed class InspectorFixture : IDisposable
    {
        internal readonly MemoryScriptSource Scripts = new();
        internal readonly LmVm Vm;
        internal readonly DebugSession Session;
        internal readonly Win32DebugWindows Windows;
        internal InspectorFixture(Func<nint, int>? pickSort = null)
        {
            Vm = new(Scripts); var port = new DebugCommandQueue { Locale = new(true) }; var log = new PlayerLog(TextWriter.Null);
            Session = new(Vm, port, log); Windows = new(port, log) { PickOffscreenSort = pickSort };
        }
        internal nint Window => Windows.InspectorHandle;
        internal nint H(int id) => GetDlgItem(Window, id);
        internal string Label(int id) => Read(H(id));
        internal LmVariable Add(string name, OperandType type, LmValue value, VariableScope scope = VariableScope.Global) => Vm.Expressions.Variables.Declare(name, type, scope, () => value);
        internal void Open() { Windows.OpenInspector(false); Wait(() => Window != 0 && Label(218).Length > 0); }
        internal void Wait(Func<bool> test)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                Session.RunPending(); if (test()) return;
                Assert.True(watch.ElapsedMilliseconds < 5000, $"detail={Label(218)}, path={Label(213)}, status={Label(234)}, count={Label(216)}"); Thread.Sleep(10);
            }
        }
        internal void Cycles() { var watch = Stopwatch.StartNew(); Wait(() => watch.ElapsedMilliseconds >= 1550); }
        internal void Cmd(int id, int code = 0) => SendMessageW(Window, 0x111, (code << 16) | id, H(id));
        internal void Toggle(int id) { SendMessageW(H(id), 0xf1, SendMessageW(H(id), 0xf0, 0, 0) == 0 ? 1 : 0, 0); Cmd(id); }
        internal void Key(int key) => PostMessageW(H(217), 0x100, (nuint)key, 0);
        internal void Search(string text) => SetWindowTextW(H(202), text);
        internal void State(int row, uint bits = 3, uint mask = 3)
        { var state = new ItemState { State = bits, StateMask = mask }; SendState(H(217), 0x102b, row, ref state); }
        internal void Row(int row) { State(-1, 0); SendMessageW(H(217), 0x1013, row, 0); State(row); }
        public void Dispose() { Windows.Dispose(); Session.Dispose(); Vm.Dispose(); }
    }

    // Install/remove a subclass on the inspector's own STA. No desktop events, foreground activation,
    // or device input. A synthetic dropped-state reply avoids displaying a desktop-clamped popup.
    private sealed class ControlProbe : IDisposable
    {
        private delegate nint Hook(int code, nint w, nint l);
        private delegate nint Sub(nint h, uint msg, nint w, nint l, nuint id, nuint data);
        [StructLayout(LayoutKind.Sequential)] private struct Called { public nint L, W; public uint Message; public nint Window; }
        [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint h, nint pid);
        [DllImport("user32")] private static extern nint SetWindowsHookExW(int type, Hook callback, nint module, uint thread);
        [DllImport("user32")] private static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);
        [DllImport("user32")] private static extern bool UnhookWindowsHookEx(nint hook);
        [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint h, Sub callback, nuint id, nuint data);
        [DllImport("comctl32")] private static extern bool RemoveWindowSubclass(nint h, Sub callback, nuint id);
        [DllImport("comctl32")] private static extern nint DefSubclassProc(nint h, uint msg, nint w, nint l);
        private readonly nint window;
        private readonly Sub callback;
        internal int Sizes, Resets;
        internal volatile bool Dropped;
        internal ControlProbe(nint h) { window = h; callback = Proc; Install(true); }
        private void Install(bool add)
        {
            bool ok = false;
            nint OnMessage(int code, nint w, nint l)
            {
                if (code >= 0 && Marshal.PtrToStructure<Called>(l) is { Message: 0x80ee } m && m.Window == window)
                    ok = add ? SetWindowSubclass(window, callback, 1, 0) : RemoveWindowSubclass(window, callback, 1);
                return CallNextHookEx(0, code, w, l);
            }
            Hook hook = OnMessage; nint registration = SetWindowsHookExW(4, hook, 0, GetWindowThreadProcessId(window, 0)); Assert.NotEqual(0, registration);
            try { SendMessageW(window, 0x80ee, 0, 0); Assert.True(ok); }
            finally { UnhookWindowsHookEx(registration); GC.KeepAlive(hook); }
        }
        private nint Proc(nint h, uint msg, nint w, nint l, nuint id, nuint data)
        {
            if (msg is 5 or 0x47) Interlocked.Increment(ref Sizes);
            if (msg == 0x14b) Interlocked.Increment(ref Resets);
            if (msg == 0x157 && Dropped) return 1;
            return DefSubclassProc(h, msg, w, l);
        }
        public void Dispose() => Install(false);
    }

    [Fact, SupportedOSPlatform("windows")]
    public void RefreshDoesNotResizeCombosOrReplaceDraftCaret()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows controls");
        using var f = new InspectorFixture(); var hp = f.Add("HP", OperandType.Integer, 20); f.Open();
        using var combo = new ControlProbe(f.H(204)); using var text = new ControlProbe(f.H(206)); using var type = new ControlProbe(f.H(208));
        using var number = new ControlProbe(f.H(221)); using var boolean = new ControlProbe(f.H(222));
        SetWindowTextW(f.H(221), "123456"); f.Cmd(221, 5); SendMessageW(f.H(221), 0x142, 0, (4 << 16) | 2);
        var caret = SendMessageW(f.H(221), 0x140, 0, 0); Assert.Equal((4 << 16) | 2, caret);
        for (int i = 0; i < 3; i++) { hp.Set(40 + i); f.Wait(() => f.Label(219).Contains((40 + i).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)); }
        Assert.Equal(0, combo.Sizes + text.Sizes + type.Sizes + number.Sizes + boolean.Sizes); Assert.Equal(0, number.Resets);
        Assert.Equal("123456", f.Label(221)); Assert.Equal(caret, SendMessageW(f.H(221), 0x140, 0, 0));
    }

    [Fact, SupportedOSPlatform("windows")]
    public void RefreshRebindsRedeclarationsWithoutDroppingSelectionOrDraft()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows controls");
        using var f = new InspectorFixture(); f.Add("HP", OperandType.Integer, 10, VariableScope.Local); f.Open(); f.Search("local:0:HP");
        f.Wait(() => f.Label(218).StartsWith("local:0:HP ·", StringComparison.Ordinal)); SetWindowTextW(f.H(221), "553"); f.Cmd(221, 5);
        for (int i = 0; i < 3; i++)
        {
            f.Vm.Expressions.Variables.ReturnFrom(0); f.Add("HP", OperandType.Integer, 40 + i, VariableScope.Local);
            f.Wait(() => f.Label(219).Contains((40 + i).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }
        Assert.Equal(0, SendMessageW(f.H(217), 0x100c, -1, 2)); Assert.Equal("553", f.Label(221)); f.Cmd(231);
        f.Wait(() => f.Session.Variables.Get("local:0:HP").Value == "553");
    }

    [Fact, SupportedOSPlatform("windows")]
    public void RefreshKeepsGridPathColumnAndScrollWhileParentIsMissing()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows controls");
        using var f = new InspectorFixture(); f.Add("map", OperandType.Integer, 0, VariableScope.Local).Resize(500, 10); f.Open(); f.Search("local:0:map");
        f.Wait(() => f.Label(218).StartsWith("local:0:map ·", StringComparison.Ordinal)); f.Key(13); f.Wait(() => f.Label(213).Contains("map", StringComparison.Ordinal));
        f.Row(200); f.Key(0x27); f.Wait(() => f.Label(218).StartsWith("local:0:map[200,1]", StringComparison.Ordinal));
        nint top = SendMessageW(f.H(217), 0x1027, 0, 0); Assert.True(top > 100);
        f.Vm.Expressions.Variables.ReturnFrom(0); f.Cycles(); Assert.Contains("map", f.Label(213), StringComparison.Ordinal); Assert.Contains("当前不存在", f.Label(234), StringComparison.Ordinal);
        Assert.Equal(0, SendMessageW(f.H(217), 0x1004, 0, 0)); f.Add("map", OperandType.Integer, 0, VariableScope.Local).Resize(500, 10);
        f.Wait(() => f.Label(218).StartsWith("local:0:map[200,1]", StringComparison.Ordinal)); Assert.Equal(top, SendMessageW(f.H(217), 0x1027, 0, 0));
    }

    [Fact]
    public void RecentSamplesWithTheSameOrderRetainTheViewVersion()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var hp = vm.Expressions.Variables.Declare("HP", OperandType.Integer, VariableScope.Global, () => 0);
        var v = new VariableInspector(vm, new(false)); var q = new BrowserRequest(new(VarCategory.Recent), 0, 4, Locate: "global:HP"); v.Browse(q, 0); hp.Set(1);
        var first = v.Browse(q, 350);
        for (int i = 2; i <= 4; i++) { hp.Set(i); var s = v.Browse(q, 350 * i); Assert.Equal(first.Located, s.Located); Assert.Equal(first.Version, s.Version); }
    }

    [Fact, SupportedOSPlatform("windows")]
    public void TranslationCompletionKeepsOptionsAndAvailabilityWaitsForCloseup()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows controls");
        using var files = new InspectorTranslationFixture(TestArtifacts.DirectoryFor("vars2-index")); using var f = new InspectorFixture(); f.Vm.Files = files.Files;
        f.Add("HP", OperandType.Integer, 3); f.Open(); using var combo = new ControlProbe(f.H(206));
        f.Session.Variables.Package = files.Translations.Package;
        f.Wait(() => IsWindowEnabled(f.H(206))); f.Cycles(); Assert.Equal(1, combo.Resets);
        combo.Dropped = true; f.Session.Variables.Package = null; f.Cycles(); Assert.Equal(1, combo.Resets);
        combo.Dropped = false; f.Cmd(206, 8); f.Wait(() => !IsWindowEnabled(f.H(206))); Assert.Equal(2, combo.Resets);
    }
}
