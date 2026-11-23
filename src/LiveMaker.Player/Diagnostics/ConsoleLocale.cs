using System.Globalization;
using System.Runtime.InteropServices;

namespace LiveMaker.Player.Diagnostics;

internal enum UiText
{
    ConsoleTitle, InspectorTitle, Run, Level, Search, All, Value, Apply, Variables, Expand, ReadOnly, ExpandHint,
    Ready, EnterCommand, UnknownCommand, Usage, Example, Shortcut, Quote, Unavailable, Toggled, OpenInspector,
    ConsoleLanguage, ConsoleLevel, FileLevel, RayLevel, Source, InstructionTrace, GameLanguage, Font, DefaultFont,
    FontPicker, FontClosed, FontMissing, ChooseFont, PickerDefault, CancelFont, FontHint, LanguageMissing, Reloaded, Layout, Overlay, Fullscreen, Scale, Shot, Closing,
    Perf, Fps, Vsync, Speed, On, Off, Failure, Offset, Indices, Bounds, Rank, UnknownVariable, Gone, SelectArray,
    Changed, SelectElement, FieldLimit, InvalidValue, QueueFull,
    // F3 console: menu bar, log tools, command line and status bar.
    CFile, CGame, CLocalization, CLog, CTools, CHelp, CShot, CShotFolder, CSaveFolder, CLogFile, CLogFolder, CHide, CQuit, CConfirmQuit,
    CFull, CSize, CLarger, CSmaller, CSpeed, CCap, CUnlimited, CCustom, CVsync, CPerf, COff, CFrames, CRuntime, CNextPage,
    COverlay, CLanguage, COriginal, CNextLanguage, CFont, CNextFont, CDefaultFont, CReload, CLayout, CDisplayLevel, CSource, CAll,
    CFileLevel, CRayLevel, CTrace, CFind, CFindNext, CFindPrevious, CCopy, CCopyAll, CSelectAll, CFindSelection, CClear, CScroll, CWrap,
    CInspector, CCommands, CUiLanguage, CLevelLabel, CSourceLabel, CFindCue, CNoMatch, CClearButton, CWrapButton, CRunButton,
    CHintEmpty, CHintMatches, CHintUnknown, CHintCompletion, CReady, CRunning, CWaiting, CWaitingInput, CCompleted, CFault, CTerminated, CLines, CChinese, CEnglish
}

/// <summary>One game/UI-thread language choice; no CultureInfo construction or satellite resources in invariant/AOT builds.</summary>
internal sealed class ConsoleLocale(bool chinese)
{
    private volatile bool chinese = chinese;
    public bool Chinese { get => chinese; set => chinese = value; }
    public string Code => Chinese ? "zh" : "en";
    public string Select(string en, string zh) => Chinese ? zh : en;
    public string State(bool enabled) => this[enabled ? UiText.On : UiText.Off];
    public string Format(UiText id, object argument) => string.Format(CultureInfo.InvariantCulture, this[id], argument);
    public string this[UiText id] => Entries.TryGetValue(id, out var pair) ? Select(pair.En, pair.Zh) : throw new ArgumentOutOfRangeException(nameof(id));

    public static ConsoleLocale Create(string? option = null)
    {
        if (option is not null) return new(option == "zh");
        // CurrentUICulture.Name is empty in an invariant-globalization release.
        if (OperatingSystem.IsWindows()) return new((GetUserDefaultUILanguage() & 0x3ff) == 4); // PRIMARYLANGID == LANG_CHINESE
        string name = CultureInfo.CurrentUICulture.Name;
        if (name.Length == 0) name = Environment.GetEnvironmentVariable("LC_ALL") ?? Environment.GetEnvironmentVariable("LC_MESSAGES") ?? Environment.GetEnvironmentVariable("LANG") ?? "";
        return new(name.StartsWith("zh", StringComparison.OrdinalIgnoreCase));
    }
    [DllImport("kernel32", ExactSpelling = true)] private static extern ushort GetUserDefaultUILanguage();

    private static readonly Dictionary<UiText, (string En, string Zh)> Entries = new()
    {
        [UiText.ConsoleTitle] = ("LiveMaker · Debug Console", "LiveMaker · 调试控制台"),
        [UiText.InspectorTitle] = ("LiveMaker · Variable Inspector", "LiveMaker · 变量修改器"),
        [UiText.Run] = ("Run", "执行"), [UiText.Level] = ("Level", "级别"), [UiText.Search] = ("Search", "搜索"),
        [UiText.All] = ("↑ All", "↑ 总览"), [UiText.Value] = ("New value", "新值"), [UiText.Apply] = ("Apply", "修改"),
        [UiText.Variables] = ("Variables", "变量"), [UiText.Expand] = ("double-click to expand", "双击展开"),
        [UiText.ReadOnly] = ("Value is read-only.", "此值为只读。"), [UiText.ExpandHint] = ("Double-click + to expand an array or table.", "双击带 + 的行展开数组或表。"),
        [UiText.Ready] = ("Debug console ready. Use the menu bar for common actions; type help for commands, Tab to complete, Up/Down for history.", "调试控制台已就绪。常用操作在菜单栏；输入 help 查看命令，Tab 补全，↑↓ 翻历史。"),
        [UiText.EnterCommand] = ("Enter a command; try help.", "请输入命令，可用 help 查看帮助。"), [UiText.UnknownCommand] = ("Unknown command: {0}. Try help.", "未知命令：{0}。输入 help 查看帮助。"),
        [UiText.Usage] = ("Usage", "用法"), [UiText.Example] = ("Example", "示例"), [UiText.Shortcut] = ("Shortcut", "快捷键"), [UiText.Quote] = ("Unclosed double quote.", "双引号未闭合。"),
        [UiText.Unavailable] = ("Unavailable in this run: {0}.", "本次运行不支持此操作：{0}。"), [UiText.Toggled] = ("Console toggled.", "已切换控制台显隐。"),
        [UiText.OpenInspector] = ("Opened variable inspector.", "已打开变量修改器。"), [UiText.ConsoleLanguage] = ("Console language", "控制台语言"),
        [UiText.ConsoleLevel] = ("Console level", "控制台级别"), [UiText.FileLevel] = ("File level", "文件日志级别"), [UiText.RayLevel] = ("raylib level", "raylib 日志级别"),
        [UiText.Source] = ("Console source", "控制台来源"), [UiText.InstructionTrace] = ("Instruction trace (level trace to display)", "指令跟踪（用 level trace 查看）"),
        [UiText.GameLanguage] = ("Game language", "游戏语言"), [UiText.Font] = ("Font", "字体"), [UiText.DefaultFont] = ("script default", "脚本默认"),
        [UiText.FontPicker] = ("Choose a font in the game window.", "请在游戏窗口选择字体。"), [UiText.FontClosed] = ("Font picker closed.", "已关闭字体选择框。"),
        [UiText.ChooseFont] = ("Choose a font", "选择字体"), [UiText.PickerDefault] = ("Default", "默认"), [UiText.CancelFont] = ("Cancel [Esc]", "取消 [Esc]"),
        [UiText.FontHint] = ("↑↓ / PgUp / PgDn · Enter or click to apply", "↑↓ / PgUp / PgDn 选择；Enter 或单击应用"),
        [UiText.FontMissing] = ("Font not found: {0}. Try font list.", "找不到字体：{0}。用 font list 查看可用字体。"),
        [UiText.LanguageMissing] = ("Language not found: {0}. Try language list.", "找不到游戏语言：{0}。用 language list 查看可用语言。"),
        [UiText.Reloaded] = ("Translations reloaded.", "已重新加载译文。"), [UiText.Layout] = ("Layout bounds", "布局边框"), [UiText.Overlay] = ("Localization panel", "本地化面板"),
        [UiText.Fullscreen] = ("Fullscreen", "全屏"), [UiText.Scale] = ("Display scale", "显示缩放率"), [UiText.Shot] = ("Saved screenshot: {0}", "已保存截图：{0}"), [UiText.Closing] = ("Closing game.", "正在关闭游戏。"),
        [UiText.Perf] = ("Performance page", "性能标题页"), [UiText.Fps] = ("Target FPS", "目标帧率"), [UiText.Vsync] = ("VSync", "垂直同步"), [UiText.Speed] = ("Game speed", "游戏速度"),
        [UiText.On] = ("on", "开"), [UiText.Off] = ("off", "关"), [UiText.Failure] = ("Operation failed: {0}", "操作失败：{0}"),
        [UiText.Offset] = ("Expected a nonnegative offset.", "偏移量须为非负整数。"), [UiText.Indices] = ("Expected nonnegative decimal indices.", "索引须为非负十进制整数。"),
        [UiText.Bounds] = ("Expected table[row,column] within the current bounds.", "请使用当前范围内的 表[行,列]。"), [UiText.Rank] = ("Array rank or index out of range.", "数组维数或下标超出范围。"),
        [UiText.UnknownVariable] = ("Unknown variable: {0}", "未知变量：{0}"), [UiText.Gone] = ("No longer available: {0}", "目标已不存在：{0}"),
        [UiText.SelectArray] = ("Select an array or table to expand.", "请选择要展开的数组或表。"), [UiText.Changed] = ("Target changed since selection; select it again.", "目标已变更，请重新选择。"),
        [UiText.SelectElement] = ("Select an element to edit.", "请选择要修改的元素。"), [UiText.FieldLimit] = ("Field exceeds its {0}-byte limit.", "字段超过 {0} 字节上限。"),
        [UiText.InvalidValue] = ("Invalid value for {0}", "无效的类型或值：{0}"), [UiText.QueueFull] = ("Debug command queue is full.", "调试命令队列已满。"),

        // F3 console. Menu shortcut captions are supplied by the native accelerator table.
        [UiText.CFile] = ("&File", "文件(&F)"), [UiText.CGame] = ("&Game", "游戏(&G)"), [UiText.CLocalization] = ("&Localization", "本地化(&L)"),
        [UiText.CLog] = ("L&og", "日志(&V)"), [UiText.CTools] = ("&Tools", "工具(&T)"), [UiText.CHelp] = ("&Help", "帮助(&H)"),
        [UiText.CShot] = ("&Screenshot", "截图(&S)"), [UiText.CShotFolder] = ("Open screenshots folder", "打开截图文件夹"),
        [UiText.CSaveFolder] = ("Open save folder", "打开存档文件夹"), [UiText.CLogFile] = ("Open &log file", "打开日志文件(&L)"),
        [UiText.CLogFolder] = ("Open log folder", "打开日志文件夹"), [UiText.CHide] = ("Hide console", "隐藏控制台"),
        [UiText.CQuit] = ("&Quit game", "退出游戏(&X)"), [UiText.CConfirmQuit] = ("Quit the game? Unsaved progress will be lost.", "确定要关闭游戏吗？未保存的进度会丢失。"),
        [UiText.CFull] = ("&Fullscreen", "全屏(&F)"), [UiText.CSize] = ("Window size", "窗口大小"), [UiText.CLarger] = ("Larger", "放大"), [UiText.CSmaller] = ("Smaller", "缩小"),
        [UiText.CSpeed] = ("Game speed", "游戏速度"), [UiText.CCap] = ("Frame rate cap", "帧率上限"), [UiText.CUnlimited] = ("Unlimited", "不限"), [UiText.CCustom] = ("Custom ({0})", "自定义（{0}）"),
        [UiText.CVsync] = ("VSync", "垂直同步"), [UiText.CPerf] = ("Performance title", "性能标题"), [UiText.COff] = ("Off", "关闭"),
        [UiText.CFrames] = ("Frames", "帧"), [UiText.CRuntime] = ("Runtime", "运行时"), [UiText.CNextPage] = ("Next page", "下一页"),
        [UiText.COverlay] = ("Localization panel", "本地化面板"), [UiText.CLanguage] = ("Game language", "游戏语言"), [UiText.COriginal] = ("Original", "原文"),
        [UiText.CNextLanguage] = ("Next", "下一个"), [UiText.CFont] = ("Choose font…", "选择字体…"), [UiText.CNextFont] = ("Next font", "下一个字体"),
        [UiText.CDefaultFont] = ("Default font", "恢复默认字体"), [UiText.CReload] = ("Reload translations", "重新加载译文"), [UiText.CLayout] = ("Layout bounds", "布局边框"),
        [UiText.CDisplayLevel] = ("Display level", "显示级别"), [UiText.CSource] = ("Source", "来源"), [UiText.CAll] = ("All", "全部"),
        [UiText.CFileLevel] = ("File log level", "文件日志级别"), [UiText.CRayLevel] = ("raylib log level", "raylib 日志级别"), [UiText.CTrace] = ("VM instruction trace", "VM 指令跟踪"),
        [UiText.CFind] = ("Find…", "查找…"), [UiText.CFindNext] = ("Find next", "查找下一个"), [UiText.CFindPrevious] = ("Find previous", "查找上一个"),
        [UiText.CCopy] = ("Copy", "复制"), [UiText.CCopyAll] = ("Copy all", "复制全部"), [UiText.CSelectAll] = ("Select all", "全选"), [UiText.CFindSelection] = ("Find selected text", "查找选中文字"),
        [UiText.CClear] = ("Clear", "清屏"), [UiText.CScroll] = ("Auto-scroll", "自动滚动"), [UiText.CWrap] = ("Word wrap", "自动换行"),
        [UiText.CInspector] = ("&Variable inspector", "变量修改器(&V)"), [UiText.CCommands] = ("Commands", "命令列表"), [UiText.CUiLanguage] = ("Interface language", "界面语言"),
        [UiText.CLevelLabel] = ("L&evel", "级别(&E)"), [UiText.CSourceLabel] = ("&Source", "来源(&O)"), [UiText.CFindCue] = ("Find in log (Ctrl+F)", "查找日志 (Ctrl+F)"),
        [UiText.CNoMatch] = ("No matches", "无匹配"), [UiText.CClearButton] = ("&Clear", "清屏(&C)"), [UiText.CWrapButton] = ("&Word wrap", "自动换行(&W)"), [UiText.CRunButton] = ("&Run", "执行(&R)"),
        [UiText.CHintEmpty] = ("Enter to run a command · Tab to complete · ↑↓ for history · help for all commands", "输入命令后回车执行 · Tab 补全 · ↑↓ 历史 · help 查看全部命令"),
        [UiText.CHintMatches] = ("Matches: {0}", "匹配：{0}"), [UiText.CHintUnknown] = ("Unknown command: {0}. Press Tab for available commands.", "未知命令：{0}。按 Tab 查看可用命令。"),
        [UiText.CHintCompletion] = ("Completion {0}: ", "补全 {0}："), [UiText.CReady] = ("Ready", "就绪"), [UiText.CRunning] = ("Running", "运行中"),
        [UiText.CWaiting] = ("Waiting", "等待中"), [UiText.CWaitingInput] = ("Waiting for input", "等待输入"), [UiText.CCompleted] = ("Completed", "已完成"),
        [UiText.CFault] = ("Error", "出错"), [UiText.CTerminated] = ("Terminated", "已终止"), [UiText.CLines] = ("Showing {0:N0} lines", "显示 {0:N0} 行"),
        [UiText.CChinese] = ("中文", "中文"), [UiText.CEnglish] = ("English", "English")
    };
}
