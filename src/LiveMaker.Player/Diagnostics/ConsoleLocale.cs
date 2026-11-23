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
    // P6-VARS: variable browser, typed editors, parallel text and session locks.
    VarFind, VarCue, VarMatch, VarText, VarType, VarRefresh, VarBoth, VarNameOnly, VarValueOnly, VarCurrent, VarOriginal, VarTranslation, VarTexts, VarNoTranslation,
    VarAll, VarGlobal, VarPersistent, VarLocal, VarAuto, VarSystem, VarFrame, VarTables, VarLocked, VarRecent, VarAllRoots, VarBack, VarGrid, VarList, VarCount,
    VarName, VarCategory, VarValue, VarParallel, VarLockColumn, VarLocation, VarStatus, VarIndex, VarField, VarInteger, VarFloat, VarBoolean, VarString, VarArray, VarTable,
    VarTableSize, VarDepth, VarAge, VarEditValue, VarApply, VarLock, VarUnlock, VarCopyAddress, VarHistory, VarFillOriginal, VarFillTranslation, VarOriginalPrefix, VarTranslationPrefix,
    VarExpandHint, VarReadOnly, VarSystemReadOnly, VarArrayReadOnly, VarGameValue, VarScanLimit, VarRecentLimit, VarIndexing, VarActive, VarFrameRestore, VarRestoreHint,
    VarMissing, VarBlocked, VarHeld, VarReleased, VarNotLocked, VarNoLocks, VarEditMenu, VarCopyName, VarCopyValue, VarCopySet, VarExpand, VarUnlockAll, VarGlobalDetail,
    VarStatusDetail, VarLocalDetail, VarAutoDetail, VarSystemDetail, VarStatusTable, VarIndexFailed, VarTypeFilter, VarBlockedOne, VarOrdinal, VarTableReadOnly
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

        // P6-VARS
        [UiText.VarFind] = ("&Find", "查找(&F)"), [UiText.VarCue] = ("Name or value (Ctrl+F)", "名称或值（Ctrl+F）"),
        [UiText.VarMatch] = ("&Match", "匹配(&M)"), [UiText.VarText] = ("Te&xt", "文本(&X)"), [UiText.VarType] = ("Type", "类型"), [UiText.VarRefresh] = ("&Refresh", "刷新(&R)"),
        [UiText.VarBoth] = ("Name and value", "名称和值"), [UiText.VarNameOnly] = ("Name only", "仅名称"), [UiText.VarValueOnly] = ("Value only", "仅值"),
        [UiText.VarCurrent] = ("Current value", "当前值"), [UiText.VarOriginal] = ("Original", "原文"), [UiText.VarTranslation] = ("Translation", "译文"),
        [UiText.VarTexts] = ("Original and translation", "原文和译文"), [UiText.VarNoTranslation] = ("No translation", "无译文"),
        [UiText.VarAll] = ("All", "全部"), [UiText.VarGlobal] = ("Global", "全局"), [UiText.VarPersistent] = ("Persistent", "永久"), [UiText.VarLocal] = ("Local", "局部"),
        [UiText.VarAuto] = ("Auto-destroyed", "自动销毁"), [UiText.VarSystem] = ("System", "系统"), [UiText.VarFrame] = ("Frame values", "帧参数"), [UiText.VarTables] = ("Tables", "数据表"),
        [UiText.VarLocked] = ("Locked", "已锁定"), [UiText.VarRecent] = ("Recently changed", "最近变化"), [UiText.VarAllRoots] = ("All variables", "全部变量"),
        [UiText.VarBack] = ("‹ &Back", "‹ 返回(&B)"), [UiText.VarGrid] = ("&Grid", "网格(&G)"), [UiText.VarList] = ("&List", "列表(&L)"), [UiText.VarCount] = ("{0} items", "共 {0} 项"),
        [UiText.VarName] = ("Name", "名称"), [UiText.VarCategory] = ("Category", "分类"), [UiText.VarValue] = ("Value", "值"), [UiText.VarParallel] = ("Original / translation", "原文 / 译文"),
        [UiText.VarLockColumn] = ("Lock", "锁定"), [UiText.VarLocation] = ("Location", "位置"), [UiText.VarStatus] = ("Status", "状态"), [UiText.VarIndex] = ("Index", "下标"), [UiText.VarField] = ("Field", "字段"),
        [UiText.VarInteger] = ("Integer", "整数"), [UiText.VarFloat] = ("Float", "浮点"), [UiText.VarBoolean] = ("Boolean", "布尔"), [UiText.VarString] = ("String", "字符串"),
        [UiText.VarArray] = ("Array", "数组"), [UiText.VarTable] = ("Table", "表"), [UiText.VarTableSize] = ("{0} records · {1} fields", "{0} 条记录 · {1} 个字段"),
        [UiText.VarDepth] = (" (depth {0})", "（深度 {0}）"), [UiText.VarAge] = ("{0}s ago", "{0} 秒前"), [UiText.VarEditValue] = ("&Value", "值(&V)"),
        [UiText.VarApply] = ("&Apply", "修改(&A)"), [UiText.VarLock] = ("Loc&k", "锁定(&K)"), [UiText.VarUnlock] = ("Unloc&k", "解锁(&K)"), [UiText.VarCopyAddress] = ("Copy a&ddress", "复制地址(&D)"),
        [UiText.VarHistory] = ("Recen&t ▾", "最近(&T) ▾"), [UiText.VarFillOriginal] = ("Fill &original", "填入原文(&O)"), [UiText.VarFillTranslation] = ("Fill tra&nslation", "填入译文(&N)"),
        [UiText.VarOriginalPrefix] = ("Orig. ", "原 "), [UiText.VarTranslationPrefix] = ("Tr. ", "译 "), [UiText.VarExpandHint] = ("Double-click or press Enter to expand", "双击或按 Enter 展开"),
        [UiText.VarReadOnly] = ("Read-only", "只读"), [UiText.VarSystemReadOnly] = ("Read-only system value", "系统只读项"),
        [UiText.VarArrayReadOnly] = ("Expand to edit individual elements", "数组本身不能直接赋值，请展开后修改元素"), [UiText.VarGameValue] = ("(now {0} in game)", "（游戏中已变为 {0}）"),
        [UiText.VarScanLimit] = ("Too many elements; only the first 200,000 were searched", "数组元素过多，只搜索了前 200,000 个"),
        [UiText.VarRecentLimit] = ("Large arrays or tables beyond 200,000 elements are not tracked", "未跟踪超出 200,000 个元素预算的数组或表"),
        [UiText.VarIndexing] = ("Building original/translation index… {0}%", "正在建立原文/译文索引… {0}%"), [UiText.VarIndexFailed] = ("Text index: {0}", "原文/译文索引：{0}"),
        [UiText.VarActive] = ("Active", "生效"), [UiText.VarFrameRestore] = ("Restored each frame", "每帧恢复"), [UiText.VarRestoreHint] = ("Scripts may read another value within a frame", "一帧之内脚本仍可能读到别的值"),
        [UiText.VarMissing] = ("Target missing", "目标不存在"), [UiText.VarBlocked] = ("{0} writes blocked", "已阻止 {0} 次写入"),
        [UiText.VarHeld] = ("Locked {0}", "已锁定 {0}"), [UiText.VarReleased] = ("Unlocked: {0}", "已解锁：{0}"), [UiText.VarNotLocked] = ("Not locked: {0}", "未锁定：{0}"), [UiText.VarNoLocks] = ("No locks", "没有已锁定的地址"),
        [UiText.VarEditMenu] = ("&Edit value…", "修改值(&E)…"), [UiText.VarCopyName] = ("Copy name", "复制名称"), [UiText.VarCopyValue] = ("Copy value", "复制值"), [UiText.VarCopySet] = ("Copy as set command", "复制为 set 命令"),
        [UiText.VarExpand] = ("Expand", "展开"), [UiText.VarUnlockAll] = ("Unlock all", "全部解锁"), [UiText.VarGlobalDetail] = ("Global variable", "全局变量"),
        [UiText.VarStatusDetail] = ("Persistent variable", "永久变量"), [UiText.VarLocalDetail] = ("Local variable", "局部变量"), [UiText.VarAutoDetail] = ("Auto-destroyed variable", "自动销毁变量"),
        [UiText.VarSystemDetail] = ("System variable", "系统变量"), [UiText.VarStatusTable] = ("Persistent table", "永久数据表"),
        [UiText.VarTypeFilter] = ("T&ype", "类型(&Y)"), [UiText.VarBlockedOne] = ("{0} write blocked", "已阻止 {0} 次写入"),
        [UiText.VarOrdinal] = ("Index", "索引"), [UiText.VarTableReadOnly] = ("Expand to edit individual cells", "请展开后修改表单元格")
    };
}
