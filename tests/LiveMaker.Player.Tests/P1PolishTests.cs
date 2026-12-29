using System.Text;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed class P1PolishTests
{
    [Fact]
    public void P1MenusAndCompletionExposeTheSpecifiedShortcutsAndDynamicArguments()
    {
        foreach (bool chinese in new[] { false, true })
        {
            var ui = new ConsoleLocale(chinese);
            var status = new DebugStatus(VmState.Running, null, ConsoleInteractionTests.ExamplePlayer("."), new(LogLevel.Info),
                LogLevel.Info, LogLevel.Info, false, ui.Code, true, null);
            var items = Flatten(ConsoleMenu.Build(ui, status, true, false)).ToArray();
            var savedir = Assert.Single(items, item => item.Id == nameof(UiText.SaveLocMenu));
            var agent = Assert.Single(items, item => item.Id == nameof(UiText.AgentMenu));
            Assert.Equal(ui[UiText.SaveLocMenu] + "\tsavedir", savedir.Text);
            Assert.Equal("savedir edit", savedir.Command);
            Assert.Equal(ui[UiText.AgentMenu] + "\tagent", agent.Text);
            Assert.Equal("agent", agent.Command);
            Assert.Equal("Text si&ze", new ConsoleLocale(false)[UiText.SizeLabel]);
            Assert.Equal("Run at ma&ximum speed", new ConsoleLocale(false)[UiText.SpeedUseMax]);
            Assert.Equal("存档位置(&C)…", new ConsoleLocale(true)[UiText.SaveLocMenu]);
            Assert.Equal("复制完整地址(&D)", new ConsoleLocale(true)[UiText.BatchCopyAddress]);
        }

        Assert.Equal(["status", "cli", "mcp", "http", "readonly"], CompletionWord.At("agent ", 6).Candidates());
        Assert.Equal(["on", "off"], CompletionWord.At("agent cli ", 10).Candidates());
        Assert.Equal(["on", "off"], CompletionWord.At("agent readonly ", 15).Candidates());
        Assert.Equal(["list", "add", "remove", "clear"], CompletionWord.At("assets ", 7).Candidates());
        var dynamic = CompletionWord.At("assets remove ", 15);
        Assert.True(dynamic.IsDynamic);
        Assert.Equal(["pack-one", "other"], dynamic.Candidates(["pack-one", "other"]));
    }

    [Fact, SupportedOSPlatform("windows")]
    public void ToolDialogPositionClampsEveryEdgeToTheMonitorWorkArea()
    {
        Assert.Equal((100, 100), Win32DebugWindows.ToolDialog.ClampToWorkArea(0, 0, 1000, 800, 300, 250, 400, 300));
        Assert.Equal((0, 0), Win32DebugWindows.ToolDialog.ClampToWorkArea(0, 0, 1000, 800, -400, -300, 400, 300));
        Assert.Equal((600, 500), Win32DebugWindows.ToolDialog.ClampToWorkArea(0, 0, 1000, 800, 1400, 1200, 400, 300));
        Assert.Equal((1920, 0), Win32DebugWindows.ToolDialog.ClampToWorkArea(1920, 0, 2560, 1440, 1700, -300, 640, 480));
    }

    [Fact]
    public void MacToolScriptsContainP1SaveLocationAndAgentRegressions()
    {
        string save = ReadSource("src/LiveMaker.Player/Shell/MacTools/save-location.js");
        Assert.Contains("const error = el('div', 'error'); error.id = 'error';", save, StringComparison.Ordinal);
        Assert.Contains("draft.gameMode == null ? 0 : draft.gameMode + 1", save, StringComparison.Ordinal);
        Assert.Contains("Number(game.value) === 0 ? null : Number(game.value) - 1", save, StringComparison.Ordinal);
        Assert.Contains("result.success === false", save, StringComparison.Ordinal);
        Assert.DoesNotContain("row(span('SaveLocBadPath')", save, StringComparison.Ordinal);

        string agent = ReadSource("src/LiveMaker.Player/Shell/MacTools/agent-control.js");
        foreach (string token in new[] { "AgentStopped", "AgentRunningCli", "AgentRunningMcp", "AgentRunningBoth", "document.activeElement !== port",
            "http.box.onchange", "copyStdio.disabled", "AgentHttpOff", "AgentLogTitle.replace('{0}'", "AgentMcpGroup", "AgentEmptyLog" })
            Assert.Contains(token, agent, StringComparison.Ordinal);
        Assert.Contains("rows.slice().reverse()", agent, StringComparison.Ordinal);
        Assert.Contains("global-error", ReadSource("src/LiveMaker.Player/Shell/MacTools/window.html"), StringComparison.Ordinal);
    }

    [Fact, SupportedOSPlatform("windows")]
    public void LauncherLanguageButtonRelabelsHeadersWithoutRecreatingTheWindow()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows launcher controls");
        Assert.Equal("游戏", new ConsoleLocale(true)[UiText.PathGame]);
        string root = PathTests.Scratch(); using var isolate = new PathTests.IsolateData(root);
        var store = new RecentGames(Assert.Fail); string game = Path.Combine(root, "Game.exe"); File.WriteAllText(game, "fixture");
        store.Started(game, "Original title", "Translated title", DateTimeOffset.Now);
        string log = Path.Combine(root, "launcher.log");
        new Win32Launcher(store, new(true), log, Assert.Fail).Choose(activate: false, shown: hwnd =>
        {
            try
            {
               nint button = GetDlgItem(hwnd, 104); Assert.Equal("EN", Text(button));
                Assert.Equal(new ConsoleLocale(true)[UiText.LauncherShortcuts], Text(GetDlgItem(hwnd, Win32Launcher.ShortcutHintId)));
                SendMessageW(hwnd, 0x111, 104, button); Assert.Equal("中文", Text(button));
                Assert.Equal(new ConsoleLocale(false)[UiText.LauncherShortcuts], Text(GetDlgItem(hwnd, Win32Launcher.ShortcutHintId)));
                nint header = SendMessageW(GetDlgItem(hwnd, Win32Launcher.ListId), 0x101f, 0, 0);
                Assert.Equal("Game", UiSnapshotVarNamesTests.Header(header, 0));
                Assert.Equal("Translation", UiSnapshotVarNamesTests.Header(header, 1));
                Assert.Equal("Last played", UiSnapshotVarNamesTests.Header(header, 2));
                SendMessageW(hwnd, 0x111, 104, button); Assert.Equal("EN", Text(button));
                header = SendMessageW(GetDlgItem(hwnd, Win32Launcher.ListId), 0x101f, 0, 0);
                Assert.Equal("游戏", UiSnapshotVarNamesTests.Header(header, 0));
                Assert.Equal("译文", UiSnapshotVarNamesTests.Header(header, 1));
                Assert.Equal("上次游玩", UiSnapshotVarNamesTests.Header(header, 2));
            }
            finally { PathNative.PostMessageW(hwnd, 0x10, 0, 0); }
        });
    }

    private static IEnumerable<ConsoleMenuItem> Flatten(IEnumerable<ConsoleMenuItem> items) => items.SelectMany(item =>
        item.Items is { } children ? Flatten(children).Prepend(item) : [item]);

    private static string ReadSource(string relative)
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, relative);
            if (File.Exists(path)) return File.ReadAllText(path, Encoding.UTF8);
            directory = directory.Parent;
        }
        throw new FileNotFoundException(relative);
    }

    [DllImport("user32")] private static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int count);
    [DllImport("user32")] private static extern int GetWindowTextLengthW(nint hwnd);
    private static string Text(nint hwnd)
    {
        var text = new StringBuilder(GetWindowTextLengthW(hwnd) + 1); GetWindowTextW(hwnd, text, text.Capacity); return text.ToString();
    }
}
