namespace LiveMaker.Player.Diagnostics;

/// <summary>The same registry drives argument counts, localized help, usage errors and shortcut discovery.</summary>
internal sealed record CommandSpec(string Name, string Args, int Min, int Max, string English, string Chinese, string Example, string? Keys = null)
{
    public string Usage => Args.Length == 0 ? Name : Name + " " + Args;
    public string? Shortcut => Keys ?? ConsoleMenu.Keys.FirstOrDefault(k => k.Id == Name)?.Caption;
    public string Detail(ConsoleLocale ui) => $"{ui[UiText.Usage]}: {Usage}\n{ui.Select(English, Chinese)}\n{ui[UiText.Example]}: {Example}" +
        (Shortcut is not { } key ? "" : $"\n{ui[UiText.Shortcut]}: {key}");
    public FormatException Invalid(ConsoleLocale ui) => new($"{ui[UiText.Usage]}: {Usage}\n{ui[UiText.Example]}: {Example}");
}

internal static class ConsoleHelp
{
    internal const string Levels = "trace|debug|info|warn|error";
    private sealed record Group(string En, string Zh, params CommandSpec[] Commands);
    private static readonly Group[] Groups =
    [
        new("Console", "控制台",
            new("help", "[COMMAND]", 0, 1, "List commands and keys, or explain one command.", "列出命令和快捷键，或查看指定命令的用法。", "help font"),
            new("lang", "[zh|en]", 0, 1, "Show or set the console UI language.", "查看或切换控制台界面语言。", "lang zh"),
            new("console", "", 0, 0, "Show or hide the console.", "显示或隐藏控制台。", "console", "F3")),
        new("Logs", "日志",
            new("level", $"[{Levels}]", 0, 1, "Show or set the console minimum; commands and replies stay visible.", "查看或设置控制台显示下限；命令回显与回复始终可见。", "level debug"),
            new("filelevel", $"[{Levels}]", 0, 1, "Show or set the minimum for new player.log entries.", "查看或设置此后写入 player.log 的最低级别。", "filelevel warn"),
            new("raylevel", $"[{Levels}]", 0, 1, "Show or set raylib's native minimum before routing.", "查看或设置 raylib 在日志分流前的最低输出级别。", "raylevel error"),
            new("filter", "[all|Player|VM|Script|Resource|Audio|Media|Save|Console]", 0, 1, "Show or filter the console source.", "查看或筛选控制台日志来源。", "filter Audio"),
            new("trace", "[on|off]", 0, 1, "Enable VM instruction tracing; level trace displays it.", "开关 VM 逐指令跟踪，用 level trace 查看。", "trace on")),
        new("Window", "窗口",
            new("perf", "[next|off|1|2|3|record [5..600|stop]]", 0, 2, "Cycle or select a title page, or record one sample per second (default: 30 seconds).", "轮换或选择性能标题页，或每秒记录一次性能数据（默认 30 秒）。", "perf record 30", "F4"),
            new("full", "[on|off]", 0, 1, "Toggle fullscreen, or explicitly enter or leave it.", "切换无边框全屏，或明确指定全屏/窗口。", "full off", "F11 / Alt+Enter"),
            new("scale", "[+|-|0.5|0.75|1|1.5|2]", 0, 1, "Show actual scale, or step/set the window size.", "查看实际缩放率，或逐档/直接设置窗口大小。", "scale 1.5", "Ctrl+= / Ctrl+-"),
            new("shot", "[FILE.png]", 0, 1, "Save the last presented frame as PNG (default: saves/screenshots).", "将最近呈现的画面保存为 PNG（默认：存档目录/screenshots）。", "shot \"my frame.png\"", "F12"),
            new("quit", "", 0, 0, "Close the game window.", "关闭游戏窗口。", "quit", "Alt+F4")),
        new("Player", "播放器", new CommandSpec("open", "PATH", 1, 1, "Open another game and close this one. Unsaved progress will be lost.", "打开另一个游戏并关闭当前游戏。未保存的进度会丢失。", "open \"D:\\Games\\Foo\\Game.exe\"", "Ctrl+O")),
        new("Translation", "本地化",
            new("overlay", "[on|off]", 0, 1, "Toggle, show or hide the localization panel.", "切换、显示或隐藏本地化面板。", "overlay off", "F6"),
            new("language", "[list|next|prev|original|add PATH|remove [ID]|sources|ID]", 0, 2, "List or select translations; add a folder, remove an external source, or list sources.", "查看或切换游戏译文；添加译文文件夹、移除指定语言的外部来源，或列出来源。", "language add \"D:\\Games\\Translations\"", "F7"),
            new("font", "[pick|cancel|list|next|prev|default|NAME]", 0, 1, "Search and preview fonts in the font dialog; cancel restores the opening font. Confirm, cycle or select by name to remember a font for this game language.", "在字体窗口搜索、预览字体；取消恢复打开时的字体。确定、循环或按名称选择后，按游戏语言记住字体。", "font \"Microsoft YaHei\"", "F8 / Shift+F8"),
            new("fontscale", "[50..200|+N|-N|reset]", 0, 1, "Show or change game text size for this language. Relative changes stop at 50% and 200%.", "查看或更改当前游戏语言的字号缩放。相对调整限于 50% 至 200%。", "fontscale +5"),
            new("reload", "", 0, 0, "Reload translations and reflow current text.", "重载译文并重新排版当前文字。", "reload", "F9"),
            new("layout", "[on|off]", 0, 1, "Toggle, show or hide layout bounds.", "切换、显示或隐藏布局边框。", "layout on", "F10")),
        new("Playback", "播放",
            new("fps", "[15..360|unlimited]", 0, 1, "Show or set the target frame rate; unlimited removes the cap.", "查看或设置整数目标帧率；unlimited 取消上限。", "fps 30"),
            new("vsync", "[on|off]", 0, 1, "Show or change the vertical sync request.", "查看或切换垂直同步请求。", "vsync on"),
            new("minimized", "on|off", 1, 1, "Limit updates and presentation to 10 FPS while minimized.", "仅在最小化时把更新和呈现降到 10 FPS。", "minimized on"),
            new("cache", "[32|64|128|256|512|default|image|texture|audio|atlas N|idle N|off|edit]", 0, 2, "Show cache statistics, choose a preset, set a budget (0–4096 MiB) or idle time (5–3600 s, 0/off), or open Cache Settings.", "查看缓存统计、选择预设、设置单项上限（0–4096 MiB）或闲置时间（5–3600 秒，0/off 关闭），或打开缓存设置。", "cache idle 60"),
            new("settings", "[reset]", 0, 1, "Show effective performance settings and their sources, or restore defaults.", "查看生效的性能设置和来源，或恢复默认值。", "settings reset"),
            new("speed", "[0.25|0.5|1|2|4]", 0, 1, "Show or set the game clock multiplier. Device audio keeps its tempo.", "查看或设置游戏时钟倍率。有声设备不变速。", "speed 2")),
        new("Variables", "变量",
            new("vars", "", 0, 0, "Open the variable inspector.", "打开变量修改器。", "vars"),
            new("find", "[NAME [OFFSET]]", 0, 2, "Search names, case-insensitively, from a zero-based offset.", "按名称搜索，忽略大小写；偏移量从零开始。", "find HP 0"),
            new("get", "ADDRESS [OFFSET]", 1, 2, "Read a value or one page of array/table elements.", "读取变量，或显示一页数组/表元素。", "get @Title"),
            // --escaped is a clipboard transport suffix. Keep the ordinary two-field interactive hint.
            new("set", "ADDRESS VALUE", 2, 3, "Set a typed value. Quote spaces and empty strings; indices start at zero. Copied multiline values use --escaped.", "按变量类型赋值。空串或含空格的参数须加双引号；索引从零开始。复制多行值时使用 --escaped。", "set @TextDelay 80"),
            new("lock", "ADDRESS [VALUE]", 1, 2, "Hold the supplied or current value, including after loading a save.", "锁定指定值或当前值，读档后仍生效。", "lock global:HP 90"),
            new("unlock", "ADDRESS|all", 1, 1, "Release one address or all locks.", "解除指定地址或全部锁。", "unlock global:HP"),
            new("locks", "", 0, 0, "List held values, status and blocked writes.", "列出锁定地址、锁定值、状态和阻止次数。", "locks"),
            new("undo", "", 0, 0, "Undo the last variable change.", "撤销上一次变量修改。", "undo"),
            new("redo", "", 0, 0, "Redo the last undone variable change.", "重做上一次撤销的变量修改。", "redo"))
    ];

    private static readonly Dictionary<string, CommandSpec> ByName = Groups.SelectMany(g => g.Commands).ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
    internal static IEnumerable<string> Names => ByName.Keys.Order(StringComparer.OrdinalIgnoreCase);
    internal static CommandSpec? Find(string name) => ByName.GetValueOrDefault(name);
    public static CommandSpec Lookup(string name, ConsoleLocale ui) => ByName.TryGetValue(name, out var command) ? command : throw new FormatException(ui.Format(UiText.UnknownCommand, name));
    public static string Summary(ConsoleLocale ui) => string.Join('\n', Groups.SelectMany(g => g.Commands.Select(c => "  " + c.Name + (c.Shortcut is not { } key ? "" : $" [{key}]") + " — " + ui.Select(c.English, c.Chinese)).Prepend(ui.Select(g.En, g.Zh) + ":")));
}
