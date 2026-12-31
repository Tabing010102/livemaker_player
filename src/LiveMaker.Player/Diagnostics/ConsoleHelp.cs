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
        new("Console", "控制台", [
            new("help", "[COMMAND]", 0, 1, "List commands and keys, or explain one command.", "列出命令和快捷键，或查看指定命令的用法。", "help font"),
            new("lang", "[zh|en]", 0, 1, "Show or set the console UI language.", "查看或切换控制台界面语言。", "lang zh"),
            .. OperatingSystem.IsWindows() ? new CommandSpec[] { new("theme", "[auto|light|dark]", 0, 1, "Show or set the Windows interface theme.", "查看或切换 Windows 界面主题。", "theme auto") } : [],
            new("console", "", 0, 0, "Show or hide the console.", "显示或隐藏控制台。", "console", "F3")]),
        new("Logs", "日志",
            new("level", $"[{Levels}]", 0, 1, "Show or set the minimum level shown in the console.", "查看或设置控制台显示的最低级别。", "level debug"),
            new("filelevel", $"[{Levels}]", 0, 1, "Show or set the minimum for new player.log entries.", "查看或设置此后写入 player.log 的最低级别。", "filelevel warn"),
            new("raylevel", $"[{Levels}]", 0, 1, "Show or set the minimum raylib log level.", "查看或设置 raylib 日志的最低级别。", "raylevel error"),
            new("filter", "[all|Player|VM|Script|Resource|Audio|Media|Save|Console]", 0, 1, "Show or filter the console source.", "查看或筛选控制台日志来源。", "filter Audio"),
            new("trace", "[on|off]", 0, 1, "Enable VM instruction tracing; level trace displays it.", "开关 VM 逐指令跟踪，用 level trace 查看。", "trace on")),
        new("Window", "窗口",
            new("perf", "[next|off|1|2|3|record [5..600|stop]]", 0, 2, "Cycle or select a title page, or record one sample per second (default: 30 seconds).", "轮换或选择性能标题页，或每秒记录一次性能数据（默认 30 秒）。", "perf record 30", "F4"),
            new("full", "[on|off]", 0, 1, "Toggle fullscreen, or turn it on or off.", "切换全屏，或用 on/off 指定。", "full off", "F11 / Alt+Enter"),
            new("scale", "[+|-|0.5|0.75|1|1.5|2]", 0, 1, "Show actual scale, or step/set the window size.", "查看实际缩放率，或逐档/直接设置窗口大小。", "scale 1.5", "Ctrl+= / Ctrl+-"),
             new("shot", "[FILE.png]", 0, 1, "Save a PNG screenshot (default: the screenshots folder in the save directory).", "截图保存为 PNG（默认在存档目录的 screenshots 里）。", "shot \"my frame.png\"", "F12"),
             new("snapshot", "[save [NOTE]|list [all|manual|auto]|note ID [NOTE]|restore ID|delete ID]", 0, int.MaxValue,
                 "Open Session Snapshots, or save, list, restore or delete session snapshots of this game.", "打开会话快照窗口，或保存、列出、恢复、删除这个游戏的会话快照。", "snapshot save"),
             new("savedir", "[edit|mode game-data|player-data|game-native|game default|game-data|player-data|game-native|PATH]", 0, 2,
                 "Show or change where saves and game data are stored (takes effect after restarting Player).", "查看或更改存档和游戏数据的存放位置（重启播放器后生效）。", "savedir mode game-data"),
             new("quit", "", 0, 0, "Close the game window.", "关闭游戏窗口。", "quit", "Alt+F4")),
        new("Player", "播放器",
            new("open", "PATH", 1, 1, "Close this game and open another.", "关闭当前游戏并打开另一个游戏。", "open \"D:\\Games\\Foo\\Game.exe\"", "Ctrl+O"),
            new("restart", "", 0, 0, "Restart the current game in this window (unsaved progress will be lost).", "在当前窗口重新启动当前游戏（未保存的进度将丢失）。", "restart")),
        new("Translation", "本地化",
            new("overlay", "[on|off]", 0, 1, "Toggle, show or hide the localization panel.", "切换、显示或隐藏本地化面板。", "overlay off", "F6"),
            new("language", "[list|next|prev|original|add PATH|remove [ID]|sources|ID]", 0, 2, "List or select translations; add a folder, remove an external source, or list sources.", "查看或切换游戏译文；添加译文文件夹、移除指定语言的外部来源，或列出来源。", "language add \"D:\\Games\\Translations\"", "F7"),
            new("assets", "[list|add PATH|remove ID|clear]", 0, 2, "Manage media packs (images and audio override the game and translations).", "查看、添加、移除或清空多媒体替换包（优先于游戏原资源和译文包）。", "assets add \"D:\\Mods\\HD-Sprites\""),
            new("font", "[pick|cancel|list|next|prev|default|NAME]", 0, 1, "Choose, list, cycle, or reset the game font (saved per language).", "选择、列出、切换或恢复默认字体（按游戏语言记住）。", "font \"Microsoft YaHei\"", "F8 / Shift+F8"),
            new("fontscale", "[50..200|+N|-N|reset]", 0, 1, "Show or change the game text size for this language (50–200%).", "查看或更改当前游戏语言的字号（50%–200%）。", "fontscale +5"),
            new("reload", "", 0, 0, "Reload translations and reflow current text.", "重载译文并重新排版当前文字。", "reload", "F9"),
            new("layout", "[on|off]", 0, 1, "Toggle, show or hide layout bounds.", "切换、显示或隐藏布局边框。", "layout on", "F10")),
        new("Playback", "播放",
            new("fps", "[15..360|unlimited]", 0, 1, "Show or set the target frame rate; unlimited removes the cap.", "查看或设置目标帧率；unlimited 不限帧率。", "fps 30"),
            new("vsync", "[on|off]", 0, 1, "Show or change VSync.", "查看或切换垂直同步。", "vsync on"),
            new("minimized", "on|off", 1, 1, "Limit to 10 FPS while minimized.", "最小化时降到 10 FPS。", "minimized on"),
            new("memsaver", "[on|off]", 0, 1, "Show or change memory saver mode. Changes apply the next time the Player starts.", "查看或切换省内存模式。更改在下次启动 Player 时生效。", "memsaver on"),
            new("cache", "[32|64|128|256|512|default|image|texture|audio|atlas N|idle N|off|edit]", 0, 2, "Show cache statistics, choose a preset, set a budget (0–4096 MiB) or idle time (5–3600 s, 0/off), or open Cache Settings.", "查看缓存统计、选择预设、设置单项上限（0–4096 MiB）或闲置时间（5–3600 秒，0/off 关闭），或打开缓存设置。", "cache idle 60"),
            new("gc", "", 0, 0, "Pause between frames for one full compacting GC and release unused GC memory. Show memory before and after, and the time taken.", "在帧间暂停，执行一次完整压缩 GC 并归还空闲的托管堆内存。显示前后用量及耗时。", "gc"),
            new("settings", "[reset]", 0, 1, "Show effective performance settings and their sources, or restore defaults.", "查看生效的性能设置和来源，或恢复默认值。", "settings reset"),
             new("speed", "[0.01..100|max|edit]", 0, 1, "Show or set game speed (max for fastest, edit for dialog; audio stays normal).", "查看或设置游戏速度（max 为最高速，edit 打开设置窗口；声音保持原速）。", "speed 8"),
             new("mute", "[on|off]", 0, 1, "Toggle or set global mute.", "切换或开启/关闭全局静音。", "mute on", "Ctrl+M"),
             new("volume", "[0..100|+N|-N|reset|edit]", 0, 1, "Show or change global volume (values above 0 unmute automatically), or open Audio Settings with edit.", "查看或调整全局音量（设为大于 0 时自动取消静音），edit 打开声音设置。", "volume 80")),
        new("Variables", "变量",
            new("vars", "", 0, 0, "Open the variable inspector.", "打开变量修改器。", "vars"),
            new("agent", "[status|cli on|off|mcp on|off|http on|off [PORT]|readonly on|off]", 0, 3,
                "Open Agent Control, or toggle local CLI / MCP / HTTP / read-only access.", "打开 Agent 控制窗口，或开关本地 CLI / MCP / HTTP / 只读模式。", "agent mcp on"),
            new("find", "[NAME [OFFSET]]", 0, 2, "Search names, case-insensitively, from a zero-based offset.", "按名称搜索，忽略大小写；偏移量从零开始。", "find HP 0"),
            new("get", "ADDRESS [OFFSET]", 1, 2, "Read a value or one page of array/table elements.", "读取变量，或显示一页数组/表元素。", "get @Title"),
            // --escaped is a clipboard transport suffix. Keep the ordinary two-field interactive hint.
            new("set", "ADDRESS VALUE", 2, 3, "Set a variable value. Quote empty text or values with spaces; indices start at 0. Add --escaped to decode \\n escapes.", "修改变量值。空文本或含空格的值请加双引号，下标从 0 开始；加 --escaped 可还原 \\n 等转义。", "set @TextDelay 80"),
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
