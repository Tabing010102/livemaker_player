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
    // Native font dialog
    FontOpened, FontSearch, FontCount, FontFilterJa, FontFilterHans, FontFilterHant, FontFilterKo, FontFilterOther,
    FontGroupPackage, FontGroupCommon, FontGroupAll, FontDefaultPackage, FontDefaultScript, FontCurrent, FontRecommended,
    FontMissingGlyphs, FontSymbol, FontUnavailable, FontEmpty, FontPreview, FontLive, FontRestore, FontOk, FontCancel, FontBanner,
    FontSampleJa, FontSampleHans, FontSampleHant, FontSampleOther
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
        [UiText.Ready] = ("Debug console ready. Type help for commands; vars opens the variable inspector.", "调试控制台已就绪。输入 help 查看命令，vars 打开变量修改器。"),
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

        // Native font dialog
        [UiText.FontOpened] = ("Opened the font dialog.", "已打开字体选择窗口。"),
        [UiText.FontSearch] = ("Search fonts (Chinese, Japanese or English name)", "搜索字体（中文、日文或英文名）"),
        [UiText.FontCount] = ("Showing {0} / {1}", "显示 {0} / 共 {1}"),
        [UiText.FontFilterJa] = ("&Only show fonts that display Japanese", "只显示能显示日文的字体(&O)"),
        [UiText.FontFilterHans] = ("&Only show fonts that display Simplified Chinese", "只显示能显示简体中文的字体(&O)"),
        [UiText.FontFilterHant] = ("&Only show fonts that display Traditional Chinese", "只显示能显示繁体中文的字体(&O)"),
        [UiText.FontFilterKo] = ("&Only show fonts that display Korean", "只显示能显示韩文的字体(&O)"),
        [UiText.FontFilterOther] = ("&Only show regular text fonts", "只显示常规文字字体(&O)"),
        [UiText.FontGroupPackage] = ("Package recommendations", "译包推荐"), [UiText.FontGroupCommon] = ("Common fonts", "常用"),
        [UiText.FontGroupAll] = ("All fonts", "全部字体"), [UiText.FontDefaultPackage] = ("Default (package font: {0})", "默认（译包字体：{0}）"),
        [UiText.FontDefaultScript] = ("Default (script font)", "默认（脚本字体）"), [UiText.FontCurrent] = ("✓ Current", "✓ 当前"),
        [UiText.FontRecommended] = ("Recommended", "推荐"), [UiText.FontMissingGlyphs] = ("Missing glyphs", "缺少字形"),
        [UiText.FontSymbol] = ("Symbol font", "符号字体"), [UiText.FontUnavailable] = ("Preview unavailable", "无法预览"),
        [UiText.FontEmpty] = ("No matching fonts found", "没有找到匹配的字体"), [UiText.FontPreview] = ("Preview", "预览"),
        [UiText.FontLive] = ("&Live preview in the game window", "在游戏画面中实时预览(&L)"),
        [UiText.FontRestore] = ("Restore &default", "恢复默认(&D)"), [UiText.FontOk] = ("O&K", "确定(&K)"), [UiText.FontCancel] = ("&Cancel", "取消(&C)"),
        [UiText.FontBanner] = ("Choosing a font… (Esc to cancel)", "正在选择字体…（Esc 取消）"),
        [UiText.FontSampleJa] = ("いろはにほへと　カタカナ　漢字\nABCabc 0123", "いろはにほへと　カタカナ　漢字\nABCabc 0123"),
        [UiText.FontSampleHans] = ("天地玄黄，宇宙洪荒。日月盈昃，辰宿列张。\nABCabc 0123", "天地玄黄，宇宙洪荒。日月盈昃，辰宿列张。\nABCabc 0123"),
        [UiText.FontSampleHant] = ("天地玄黃，宇宙洪荒。日月盈昃，辰宿列張。\nABCabc 0123", "天地玄黃，宇宙洪荒。日月盈昃，辰宿列張。\nABCabc 0123"),
        [UiText.FontSampleOther] = ("The quick brown fox jumps over the lazy dog.\n0123456789", "The quick brown fox jumps over the lazy dog.\n0123456789")
    };
}
