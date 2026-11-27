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
    VarExpandHint, VarReadOnly, VarGameValue, VarScanLimit, VarRecentLimit, VarIndexing, VarActive, VarFrameRestore,
    VarMissing, VarBlocked, VarHeld, VarReleased, VarNotLocked, VarNoLocks, VarEditMenu, VarCopyName, VarCopyValue, VarCopySet, VarExpand, VarUnlockAll, VarGlobalDetail,
    VarStatusDetail, VarLocalDetail, VarAutoDetail, VarSystemDetail, VarStatusTable, VarIndexFailed, VarTypeFilter, VarBlockedOne, VarOrdinal,
    // F3 console: menu bar, log tools, command line and status bar.
    CFile, CGame, CLocalization, CLog, CTools, CHelp, CShot, CShotFolder, CSaveFolder, CLogFile, CLogFolder, CHide, CQuit, CConfirmQuit,
    CFull, CSize, CLarger, CSmaller, CSpeed, CCap, CUnlimited, CCustom, CVsync, CPerf, COff, CFrames, CRuntime, CNextPage,
    COverlay, CLanguage, COriginal, CNextLanguage, CFont, CNextFont, CDefaultFont, CReload, CLayout, CDisplayLevel, CSource, CAll,
    CFileLevel, CRayLevel, CTrace, CFind, CFindNext, CFindPrevious, CCopy, CCopyAll, CSelectAll, CFindSelection, CClear, CScroll, CWrap,
    CInspector, CCommands, CUiLanguage, CLevelLabel, CSourceLabel, CFindCue, CNoMatch, CClearButton, CWrapButton, CRunButton,
    CHintEmpty, CHintMatches, CHintUnknown, CHintCompletion, CReady, CRunning, CWaiting, CWaitingInput, CCompleted, CFault, CTerminated, CLines, CChinese, CEnglish,
    // Native font dialog
    FontOpened, FontSearch, FontCount, FontFilterJa, FontFilterHans, FontFilterHant, FontFilterKo, FontFilterOther,
    FontGroupPackage, FontGroupCommon, FontGroupAll, FontDefaultPackage, FontDefaultScript, FontCurrent, FontRecommended,
    FontMissingGlyphs, FontSymbol, FontUnavailable, FontEmpty, FontPreview, FontLive, FontRestore, FontOk, FontCancel, FontBanner,
    FontSampleJa, FontSampleHans, FontSampleHant, FontSampleOther,
    // P6-PATHS: file dialogs, localization sources, launcher and game-to-game navigation.
    PathOpen, PathRecent, PathEmpty, PathShotAs, PathSaveShot, PathPng, PathChooseGame, PathGameFilter, PathAllFiles,
    PathChooseTranslation, PathLoad, PathBanner, PathAddMenu, PathRemoveMenu, PathAddRow, PathRemoveRow, PathPanel,
    PathLanguage, PathFont, PathReload, PathLayout, PathHint, PathOriginal, PathBuiltInDir, PathSource, PathMissing,
    PathNoPackages, PathBadPackage, PathSwitched, PathLoaded, PathLoadedMany, PathRemoved, PathFixed, PathBuiltIn, PathPackageCount,
    PathGame, PathTranslation, PathLastPlayed, PathToday, PathYesterday, PathRemoveRecent, PathPlay, PathMissingGame, PathEmptyRecent,
    PathEmptyHelp, PathNotGame, PathConfirmOpen, PathOpening, PathFaultTitle, PathFault, PathOneDrop, PathBadDrop,
    // Game text size (F8 and localization menu).
    SizeLabel, SizeMenu, SizeUp, SizeDown, SizeReset, SizeStatus, SizeOriginal, SizeHans, SizeHant,
    // P6-PERF-SETTINGS: performance preferences, cache statistics and timed recordings.
    PsPowerSaving, PsMinimized, MemSaver, MemSaverName, MemSaverPending, PsCache, PsRecommended, PsCustom, PsCustomCache, PsShowCache, PsRecord, PsStop, PsFolder,
    PsVolume, PsQuiet, PsCustomLog, PsCurrent, PsPinned, PsBudget, PsDeltas, PsImage, PsTexture, PsAudio, PsAtlas, PsPreset, PsCacheNote,
    PsRecordingStarted, PsAlreadyRecording, PsNotRecording, PsSummary, PsCli, PsSaved, PsDefault, PsSetting, PsGlobalPath, PsGamePath,
    PsInvalidField, PsSettingsError, PsExpectedObject,
    // P6-CACHE-PRESETS: cache tiers, idle eviction and the modeless cache editor.
    CacheLeast, CacheDefaultTier, CacheIdle, CacheSeconds, CacheOff, CacheIdleReply, CacheTen, CacheThirty, CacheMinute, CacheFiveMinutes, CacheNever,
    CacheEdit, CacheTitle, CacheOpened, CachePreset, CacheBudget, CacheImage, CacheTexture, CacheAudio, CacheGlyphs, CacheEvict, CacheUnit, CacheDisable,
    CacheExplanation, CacheRestore, CacheBudgetError, CacheIdleError, PsFontStorage, GcCollect, GcResult,
    // P6-VARNAMES: inspector display aliases.
    VarTranslatedName,
    // P6-VARS2: stable selection, batch editing and shared variable history.
    VarUnavailable, VarAutoRefresh, VarSelected, VarNewValues, VarMixed, BatchEdit, BatchMenu, BatchTitle, BatchTargets, BatchAll,
    BatchOperation, BatchSet, BatchAdd, BatchSubtract, BatchMultiply, BatchInvert, BatchAlsoLock, BatchColumns, BatchAddress, BatchCurrent, BatchNew,
    BatchMore, BatchReadOnly, BatchWrongType, BatchInvalid, BatchOverflow, BatchLength, BatchContainer, BatchMissing, BatchUnchanged, BatchPreview,
    BatchLimit, BatchDone, BatchLockMenu, BatchUnlockMenu, BatchLocked, BatchUnlocked, BatchSkipped, VarUndo, VarRedo, UndoDone, RedoDone,
    UndoSkipped, RedoSkipped, UndoSingle, RedoSingle, NoUndo, NoRedo, BatchCopyAddress,
    // P6-VARS3: header sorting and snapshot comparisons.
    VarSortBy, VarAscending, VarDescending, VarDefaultOrder, VarSnapshot, VarSnapshotState, VarNoSnapshot, VarRecordSnapshot,
    VarWithinResults, VarCompare, VarChanged, VarUnchanged, VarIncreased, VarDecreased, VarSnapshotValue, VarSnapshotLimit,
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
    public string Format(UiText id, params object[] arguments) => string.Format(CultureInfo.InvariantCulture, this[id], arguments);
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
        [UiText.PsFontStorage] = ("Font sources: {0} mapped ({1} resident), {2} managed", "字体源：映射 {0}（驻留 {1}），托管 {2}"),
        [UiText.GcCollect] = ("Run full GC", "执行完整 GC"),
        [UiText.GcResult] = ("Full GC: {0:F1} ms (before → after, MiB)\nHeap: {1:F1} → {2:F1} · GC committed: {3:F1} → {4:F1}\nWS: {5:F1} → {6:F1} · Private: {7:F1} → {8:F1}",
            "完整 GC：{0:F1} ms（执行前 → 执行后，MiB）\nHeap：{1:F1} → {2:F1} · GC 已提交：{3:F1} → {4:F1}\nWS：{5:F1} → {6:F1} · 私有提交：{7:F1} → {8:F1}"),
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

        // P6-VARS
        [UiText.VarFind] = ("&Find", "查找(&F)"), [UiText.VarCue] = ("Name or value, e.g. >100, 10..20 (Ctrl+F)", "名称或值，如 >100、10..20（Ctrl+F）"),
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
        [UiText.VarReadOnly] = ("Read-only", "只读"), [UiText.VarGameValue] = ("(now {0} in game)", "（游戏中已变为 {0}）"),
        [UiText.VarScanLimit] = ("Too many elements; only the first 200,000 were searched", "数组元素过多，只搜索了前 200,000 个"),
        [UiText.VarRecentLimit] = ("Arrays and tables over 200,000 elements are not tracked", "超过 200,000 个元素的数组和表不跟踪变化"),
        [UiText.VarIndexing] = ("Building original/translation index… {0}%", "正在建立原文/译文索引… {0}%"), [UiText.VarIndexFailed] = ("Text index: {0}", "原文/译文索引：{0}"),
        [UiText.VarActive] = ("Active", "生效"), [UiText.VarFrameRestore] = ("Restored each frame", "每帧恢复"),
        [UiText.VarMissing] = ("Target missing", "目标不存在"), [UiText.VarBlocked] = ("{0} writes blocked", "已阻止 {0} 次写入"),
        [UiText.VarHeld] = ("Locked {0}", "已锁定 {0}"), [UiText.VarReleased] = ("Unlocked: {0}", "已解锁：{0}"), [UiText.VarNotLocked] = ("Not locked: {0}", "未锁定：{0}"), [UiText.VarNoLocks] = ("No locks", "没有已锁定的地址"),
        [UiText.VarEditMenu] = ("&Edit value…", "修改值(&E)…"), [UiText.VarCopyName] = ("Copy name", "复制名称"), [UiText.VarCopyValue] = ("Copy value", "复制值"), [UiText.VarCopySet] = ("Copy as set command", "复制为 set 命令"),
        [UiText.VarExpand] = ("Expand", "展开"), [UiText.VarUnlockAll] = ("Unlock all", "全部解锁"), [UiText.VarGlobalDetail] = ("Global variable", "全局变量"),
        [UiText.VarStatusDetail] = ("Persistent variable", "永久变量"), [UiText.VarLocalDetail] = ("Local variable", "局部变量"), [UiText.VarAutoDetail] = ("Auto-destroyed variable", "自动销毁变量"),
        [UiText.VarSystemDetail] = ("System variable", "系统变量"), [UiText.VarStatusTable] = ("Persistent table", "永久数据表"),
        [UiText.VarTypeFilter] = ("T&ype", "类型(&Y)"), [UiText.VarBlockedOne] = ("{0} write blocked", "已阻止 {0} 次写入"),
        [UiText.VarOrdinal] = ("Index", "索引"),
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
        [UiText.CChinese] = ("中文", "中文"), [UiText.CEnglish] = ("English", "English"),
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
        [UiText.FontRestore] = ("Restore &default", "恢复默认(&D)"), [UiText.FontOk] = ("OK", "确定"), [UiText.FontCancel] = ("Cancel", "取消"),
        [UiText.FontBanner] = ("Choosing a font… (Esc to cancel)", "正在选择字体…（Esc 取消）"),
        [UiText.FontSampleJa] = ("いろはにほへと　カタカナ　漢字\nABCabc 0123", "いろはにほへと　カタカナ　漢字\nABCabc 0123"),
        [UiText.FontSampleHans] = ("天地玄黄，宇宙洪荒。日月盈昃，辰宿列张。\nABCabc 0123", "天地玄黄，宇宙洪荒。日月盈昃，辰宿列张。\nABCabc 0123"),
        [UiText.FontSampleHant] = ("天地玄黃，宇宙洪荒。日月盈昃，辰宿列張。\nABCabc 0123", "天地玄黃，宇宙洪荒。日月盈昃，辰宿列張。\nABCabc 0123"),
        [UiText.FontSampleOther] = ("The quick brown fox jumps over the lazy dog.\n0123456789", "The quick brown fox jumps over the lazy dog.\n0123456789"),

        // P6-PATHS
        [UiText.PathOpen] = ("&Open game…", "打开游戏(&O)…"), [UiText.PathRecent] = ("Recently played", "最近玩过的游戏"), [UiText.PathEmpty] = ("(empty)", "（空）"),
        [UiText.PathShotAs] = ("Save screenshot &as…", "截图另存为(&A)…"), [UiText.PathSaveShot] = ("Save screenshot", "保存截图"), [UiText.PathPng] = ("PNG image (*.png)", "PNG 图片 (*.png)"),
        [UiText.PathChooseGame] = ("Choose a LiveMaker 3 game", "选择 LiveMaker 3 游戏"), [UiText.PathGameFilter] = ("LiveMaker games (*.exe;*.ext;*.dat)", "LiveMaker 游戏 (*.exe;*.ext;*.dat)"), [UiText.PathAllFiles] = ("All files (*.*)", "所有文件 (*.*)"),
        [UiText.PathChooseTranslation] = ("Choose a translation folder", "选择译文文件夹"), [UiText.PathLoad] = ("Load", "载入"),
        [UiText.PathBanner] = ("Choosing a translation folder… (Esc to cancel)", "正在选择译文文件夹…（Esc 取消）"),
        [UiText.PathAddMenu] = ("L&oad a translation from another folder…", "载入其他位置的译文(&O)…"), [UiText.PathRemoveMenu] = ("&Remove the current translation source", "移除当前译文来源(&R)"),
        [UiText.PathAddRow] = ("Load a translation from another folder… (or drop a folder on the game)", "载入其他位置的译文…（也可以把文件夹拖进游戏窗口）"), [UiText.PathRemoveRow] = ("Remove this translation source", "移除此译文来源"),
        [UiText.PathPanel] = ("Localization  ·  F6 close", "本地化设置  ·  F6 关闭"), [UiText.PathLanguage] = ("Language: {0}", "语言：{0}"), [UiText.PathFont] = ("Font: {0}", "字体：{0}"),
        [UiText.PathReload] = ("Reload translations (also watches file changes)", "重新加载译文（文件变化时自动重载）"), [UiText.PathLayout] = ("Layout bounds: {0}", "布局边界：{0}"),
        [UiText.PathHint] = ("↑↓ select, ←→ change, Enter to run; {0} diagnostics", "↑↓ 选择，←→ 切换，Enter 执行；诊断 {0} 条"),
        [UiText.PathOriginal] = ("Source: original (game files)", "来源：原文（游戏文件）"), [UiText.PathBuiltInDir] = ("game folder", "游戏目录"), [UiText.PathSource] = ("Source: {0}", "来源：{0}"), [UiText.PathMissing] = (" (missing)", "（找不到）"),
        [UiText.PathNoPackages] = ("No translation package or VNTT message folder was found in “{0}”.", "“{0}”里没有找到译文包或 VNTT 译文文件夹。"),
        [UiText.PathBadPackage] = ("Cannot load translation: {0}", "无法载入译文：{0}"), [UiText.PathSwitched] = ("Switched to: {0}", "已切换到：{0}"), [UiText.PathLoaded] = ("Loaded translation: {0}", "已载入译文：{0}"), [UiText.PathLoadedMany] = ("Loaded {0} translations, current: {1}", "已载入 {0} 个译文，当前：{1}"),
        [UiText.PathRemoved] = ("Removed translation source: {0}", "已移除译文来源：{0}"), [UiText.PathFixed] = ("Built-in translations cannot be removed.", "内置译文不能移除。"), [UiText.PathBuiltIn] = ("built-in", "内置"), [UiText.PathPackageCount] = ("{0} translations", "{0} 个译文"),
        [UiText.PathGame] = ("Game", "游戏"), [UiText.PathTranslation] = ("Translation", "译文"), [UiText.PathLastPlayed] = ("Last played", "上次游玩"),
        [UiText.PathToday] = ("Today {0}", "今天 {0}"), [UiText.PathYesterday] = ("Yesterday {0}", "昨天 {0}"), [UiText.PathRemoveRecent] = ("&Remove from list", "从列表中移除(&R)"), [UiText.PathPlay] = ("&Play", "开始游戏(&S)"),
        [UiText.PathMissingGame] = ("Game file not found: {0}", "找不到游戏文件：{0}"), [UiText.PathEmptyRecent] = ("No games yet.", "还没有游玩记录。"), [UiText.PathEmptyHelp] = ("Click \"Open game…\", or drop a game EXE or folder here.", "点击“打开游戏…”，或把游戏 EXE、游戏文件夹拖到这里。"),
        [UiText.PathNotGame] = ("This is not a LiveMaker 3 game: {0}", "这不是 LiveMaker 3 游戏：{0}"), [UiText.PathConfirmOpen] = ("Close the current game and open “{0}”? Unsaved progress will be lost.", "要关闭当前游戏并打开“{0}”吗？未保存的进度会丢失。"), [UiText.PathOpening] = ("Opening game: {0}", "正在打开游戏：{0}"),
        [UiText.PathFaultTitle] = ("LiveMaker Player — Cannot open the game", "LiveMaker Player — 无法打开游戏"), [UiText.PathFault] = ("Cannot open this game:\n{0}\n\nReason: {1}\n\nLog: {2}", "无法打开这个游戏：\n{0}\n\n原因：{1}\n\n详细日志：{2}"),
        [UiText.PathOneDrop] = ("Drop only one file or folder at a time.", "一次只能拖入一个文件或文件夹。"), [UiText.PathBadDrop] = ("Unrecognized item: {0}. Drop a translation folder, game EXE or game folder.", "不能识别拖入的内容：{0}。可以拖入译文文件夹、游戏 EXE 或游戏文件夹。"),

        [UiText.SizeLabel] = ("Text size(&Z)", "字号(&Z)"), [UiText.SizeMenu] = ("Text size ({0}%)", "字号（{0}%）"),
        [UiText.SizeUp] = ("Larger (+5%)", "放大 5%"), [UiText.SizeDown] = ("Smaller (−5%)", "缩小 5%"), [UiText.SizeReset] = ("Reset to 100%", "恢复 100%"),
        [UiText.SizeStatus] = ("Text size: {0}% ({1})", "字号缩放：{0}%（{1}）"), [UiText.SizeOriginal] = ("original", "原文"),
        [UiText.SizeHans] = ("Simplified Chinese", "简体中文"), [UiText.SizeHant] = ("Traditional Chinese", "繁体中文"),

        // P6-PERF-SETTINGS
        [UiText.PsPowerSaving] = ("30 (power saving)", "30（省电）"), [UiText.PsMinimized] = ("Limit to 10 FPS when minimized", "最小化时降到 10 FPS"),
        [UiText.MemSaver] = ("Memory saver (after restart)", "省内存模式（重启后生效）"), [UiText.MemSaverName] = ("Memory saver", "省内存模式"),
        [UiText.MemSaverPending] = (", takes effect after restarting the Player", "，重启 Player 后生效"),
        [UiText.PsCache] = ("Cache", "缓存"), [UiText.PsRecommended] = ("Standard (recommended)", "标准（推荐）"), [UiText.PsCustom] = ("Custom", "自定义"),
        [UiText.PsCustomCache] = ("Custom (image {0} / texture {1} / audio {2} / atlas {3} MiB)", "自定义（图片 {0} / 纹理 {1} / 音频 {2} / 字形 {3} MiB）"),
        [UiText.PsShowCache] = ("Show cache statistics", "显示缓存统计"), [UiText.PsRecord] = ("Record performance for 30 seconds", "记录 30 秒性能数据"),
        [UiText.PsStop] = ("Stop recording ({0} s left)", "停止记录（还剩 {0} 秒）"), [UiText.PsFolder] = ("Open performance recordings folder", "打开性能记录文件夹"),
        [UiText.PsVolume] = ("Log volume", "日志量"), [UiText.PsQuiet] = ("Quiet", "安静"), [UiText.PsCustomLog] = ("Custom (file {0}, raylib {1})", "自定义（文件 {0}，raylib {1}）"),
        [UiText.PsCurrent] = ("Current", "当前"), [UiText.PsPinned] = ("Pinned", "固定"), [UiText.PsBudget] = ("Budget", "上限"),
        [UiText.PsDeltas] = ("Hits / misses / evictions (since last cache)", "命中 / 未命中 / 淘汰（自上次 cache 起）"),
        [UiText.PsImage] = ("Image", "图片"), [UiText.PsTexture] = ("Texture", "纹理"), [UiText.PsAudio] = ("Audio", "音频"), [UiText.PsAtlas] = ("Glyph atlas", "字形图集"),
        [UiText.PsPreset] = ("Preset: {0}", "预设：{0}"),
        [UiText.PsCacheNote] = ("Pinned resources are in use by the current scene and cannot be evicted.", "“固定”是当前画面正在使用、不能淘汰的部分。"),
        [UiText.PsRecordingStarted] = ("Recording performance: {0}", "正在记录性能数据：{0}"), [UiText.PsAlreadyRecording] = ("Already recording ({0} s left).", "正在记录（还剩 {0} 秒）。"),
        [UiText.PsNotRecording] = ("No performance recording is in progress.", "当前没有正在进行的性能记录。"),
        [UiText.PsSummary] = ("Average FPS: {0:F1} · p95 frame time: {1:F1} ms · Alloc: {2:F1} MiB/s · GC 0/1/2: {3}/{4}/{5} · Peak working set: {6:F1} MiB\n{7}",
            "平均 FPS：{0:F1} · p95 帧时间：{1:F1} ms · Alloc：{2:F1} MiB/s · GC 0/1/2：{3}/{4}/{5} · 工作集峰值：{6:F1} MiB\n{7}"),
        [UiText.PsCli] = ("command line", "命令行"), [UiText.PsSaved] = ("saved", "已保存"), [UiText.PsDefault] = ("default", "默认"), [UiText.PsSetting] = ("{0}: {1} ({2})", "{0}：{1}（{2}）"),
        [UiText.PsGlobalPath] = ("Global settings: {0}", "全局设置：{0}"), [UiText.PsGamePath] = ("Game settings: {0}", "游戏设置：{0}"),
        [UiText.PsInvalidField] = ("Ignoring invalid {0} in {1}.", "已忽略 {1} 中无效的 {0}。"), [UiText.PsSettingsError] = ("Player settings ({0}): {1}", "播放器设置（{0}）：{1}"),
        [UiText.PsExpectedObject] = ("Expected a settings object.", "设置文件的根必须是对象。"),

        // P6-CACHE-PRESETS
        [UiText.CacheLeast] = ("32 MiB (least memory)", "32 MiB（最省内存）"), [UiText.CacheDefaultTier] = ("128 MiB (default)", "128 MiB（默认）"),
        [UiText.CacheIdle] = ("Evict when idle", "闲置淘汰"), [UiText.CacheSeconds] = ("{0} s", "{0} 秒"), [UiText.CacheOff] = ("off", "关闭"),
        [UiText.CacheIdleReply] = ("Evict when idle: {0}", "闲置淘汰：{0}"), [UiText.CacheTen] = ("10 s", "10 秒"), [UiText.CacheThirty] = ("30 s (default)", "30 秒（默认）"),
        [UiText.CacheMinute] = ("1 min", "1 分钟"), [UiText.CacheFiveMinutes] = ("5 min", "5 分钟"), [UiText.CacheNever] = ("Never", "不淘汰"),
        [UiText.CacheEdit] = ("Cache &settings…", "缓存设置(&S)…"), [UiText.CacheTitle] = ("Cache Settings", "缓存设置"), [UiText.CacheOpened] = ("Opened Cache Settings.", "已打开缓存设置。"),
        [UiText.CachePreset] = ("&Preset", "预设(&P)"), [UiText.CacheBudget] = ("Budget (MiB)", "上限（MiB）"), [UiText.CacheImage] = ("&Image", "图片(&I)"),
        [UiText.CacheTexture] = ("&Texture", "纹理(&T)"), [UiText.CacheAudio] = ("&Audio", "音频(&A)"), [UiText.CacheGlyphs] = ("Font &glyphs", "字形图集(&G)"),
        [UiText.CacheEvict] = ("&Evict when idle", "闲置淘汰(&E)"), [UiText.CacheUnit] = ("s", "秒"), [UiText.CacheDisable] = ("&Never", "不淘汰(&N)"),
        [UiText.CacheExplanation] = ("Resources in use are never evicted, so usage can exceed the budget.\r\nResources idle longer than the set time are released.",
            "正在使用的资源不会被淘汰，用量可能超过上限。\r\n闲置超过设定时间的资源会被释放。"),
        [UiText.CacheRestore] = ("Restore &defaults", "恢复默认(&D)"), [UiText.CacheBudgetError] = ("{0} budget must be between 0 and 4096 MiB.", "{0}上限须在 0–4096 MiB 之间。"),
        [UiText.CacheIdleError] = ("Idle time must be between 5 and 3600 seconds.", "闲置时间须在 5–3600 秒之间。"),

        // P6-VARNAMES
        [UiText.VarTranslatedName] = ("Translated name", "译名"),

        // P6-VARS2
        [UiText.VarUnavailable] = ("{0} is not available", "{0} 当前不存在"), [UiText.VarAutoRefresh] = ("Auto-refre&sh", "自动刷新(&S)"),
        [UiText.VarSelected] = ("{0:N0} selected ({1})", "已选 {0:N0} 项（{1}）"), [UiText.VarNewValues] = ("New value for {0:N0} items", "{0:N0} 项的新值"), [UiText.VarMixed] = ("Mixed types", "类型不一致"),
        [UiText.BatchEdit] = ("Batc&h edit…", "批量修改(&H)…"), [UiText.BatchMenu] = ("Batc&h edit…\tCtrl+B", "批量修改(&H)…\tCtrl+B"), [UiText.BatchTitle] = ("Batch edit", "批量修改"),
        [UiText.BatchTargets] = ("Targets: {0:N0} ({1})", "对象：{0:N0} 项（{1}）"), [UiText.BatchAll] = ("Targets: all {0:N0} items in the list", "对象：当前列表全部 {0:N0} 项"),
        [UiText.BatchOperation] = ("&Operation", "操作(&O)"), [UiText.BatchSet] = ("Set to", "设为"), [UiText.BatchAdd] = ("Add", "加"), [UiText.BatchSubtract] = ("Subtract", "减"),
        [UiText.BatchMultiply] = ("Multiply by", "乘以"), [UiText.BatchInvert] = ("Invert Boolean", "布尔取反"), [UiText.BatchAlsoLock] = ("Also &lock", "同时锁定(&L)"),
        [UiText.BatchColumns] = ("All &columns of selected rows", "所选行的所有列(&C)"), [UiText.BatchAddress] = ("Address", "地址"), [UiText.BatchCurrent] = ("Current", "当前值"), [UiText.BatchNew] = ("New", "新值"),
        [UiText.BatchMore] = ("…and {0:N0} more", "…另有 {0:N0} 项"), [UiText.BatchReadOnly] = ("Skipped: read-only", "跳过：只读"), [UiText.BatchWrongType] = ("Skipped: wrong type", "跳过：类型不符"),
        [UiText.BatchInvalid] = ("Skipped: invalid value", "跳过：值无效"), [UiText.BatchOverflow] = ("Skipped: out of range", "跳过：超出范围"),
        [UiText.BatchLength] = ("Skipped: too long for field", "跳过：超过字段长度"), [UiText.BatchContainer] = ("Skipped: array or table", "跳过：数组或表"), [UiText.BatchMissing] = ("Skipped: missing", "跳过：不存在"),
        [UiText.BatchUnchanged] = ("Unchanged", "不变"), [UiText.BatchPreview] = ("{0:N0} to change, {1:N0} unchanged, {2:N0} skipped", "将修改 {0:N0} 项，不变 {1:N0} 项，跳过 {2:N0} 项"),
        [UiText.BatchLimit] = ("Up to 200,000 items per batch", "一次最多修改 200,000 项"), [UiText.BatchDone] = ("Batch edit: {0:N0} changed, {1:N0} skipped", "批量修改：修改 {0:N0} 项，跳过 {1:N0} 项"),
        [UiText.BatchLockMenu] = ("&Lock selected", "锁定所选(&K)"), [UiText.BatchUnlockMenu] = ("&Unlock selected", "解锁所选(&U)"),
        [UiText.BatchLocked] = ("Locked {0:N0} items", "已锁定 {0:N0} 项"), [UiText.BatchUnlocked] = ("Unlocked {0:N0} items", "已解锁 {0:N0} 项"), [UiText.BatchSkipped] = (", {0:N0} skipped", "，跳过 {0:N0} 项"),
        [UiText.VarUndo] = ("&Undo", "撤销(&U)"), [UiText.VarRedo] = ("R&edo", "重做(&E)"), [UiText.UndoDone] = ("Undo: restored {0:N0}", "撤销：恢复 {0:N0} 项"),
        [UiText.RedoDone] = ("Redo: changed {0:N0}", "重做：修改 {0:N0} 项"), [UiText.UndoSkipped] = ("Undo: restored {0:N0}; {1:N0} changed by the game, left as is", "撤销：恢复 {0:N0} 项，{1:N0} 项已被游戏改动，未恢复"),
        [UiText.RedoSkipped] = ("Redo: changed {0:N0}; {1:N0} changed by the game, left as is", "重做：修改 {0:N0} 项，{1:N0} 项已被游戏改动，未修改"),
        [UiText.UndoSingle] = ("Undo: {0}: {1} → {2}", "撤销：{0}：{1} → {2}"), [UiText.RedoSingle] = ("Redo: {0}: {1} → {2}", "重做：{0}：{1} → {2}"),
        [UiText.NoUndo] = ("Nothing to undo", "没有可撤销的修改"), [UiText.NoRedo] = ("Nothing to redo", "没有可重做的修改"),
        [UiText.BatchCopyAddress] = ("Copy a&ddress", "复制完整地址"),

        // P6-VARS3
        [UiText.VarSortBy] = ("Sort by {0}", "按“{0}”排序"), [UiText.VarAscending] = ("Ascending", "升序"),
        [UiText.VarDescending] = ("Descending", "降序"), [UiText.VarDefaultOrder] = ("Default order", "默认排序"),
        [UiText.VarSnapshot] = ("Snapshot", "快照"), [UiText.VarSnapshotState] = ("{0:HH:mm:ss} · {1:N0} values", "{0:HH:mm:ss} · {1:N0} 项"), [UiText.VarNoSnapshot] = ("None", "未记录"),
        [UiText.VarRecordSnapshot] = ("Sna&pshot", "记录快照(&P)"), [UiText.VarWithinResults] = ("&Within results", "仅当前结果(&W)"), [UiText.VarCompare] = ("&Compare", "对比(&C)"),
        [UiText.VarChanged] = ("Changed", "已变化"), [UiText.VarUnchanged] = ("Unchanged", "未变化"), [UiText.VarIncreased] = ("Increased", "增加"), [UiText.VarDecreased] = ("Decreased", "减少"),
        [UiText.VarSnapshotValue] = ("Snapshot", "快照值"), [UiText.VarSnapshotLimit] = ("The snapshot holds the first 200,000 values", "快照只记录了前 200,000 个值"),
    };
}
