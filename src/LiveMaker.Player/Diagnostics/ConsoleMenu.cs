using System.Globalization;
using LiveMaker.Player.Overlay;

namespace LiveMaker.Player.Diagnostics;

internal sealed record ConsoleMenuItem(string Id, string Text, string? Command = null, bool Enabled = true, bool Checked = false,
    bool Radio = false, ConsoleMenuItem[]? Items = null)
{
    public static readonly ConsoleMenuItem Separator = new("-", "", Enabled: false);
    public string? OpenTitle { get; init; }
    public string? SecondCommand { get; init; }
}

/// <summary>Virtual keys, captions and native command IDs share one binding (F3 remains the shared toggle).</summary>
internal sealed record ConsoleKey(string Id, string Caption, ushort Key, byte Modifiers = 0);

internal static class ConsoleMenu
{
    private const byte Shift = 4, Ctrl = 8;
    public static readonly ConsoleKey[] Keys = [new(nameof(UiText.PathOpen), "Ctrl+O", 'O', Ctrl), new("shot", "F12", 0x7b), new(nameof(UiText.CHide), "F3", 0x72), new("full", "F11", 0x7a),
        new("scale +", "Ctrl+=", 0xbb, Ctrl), new("scale -", "Ctrl+-", 0xbd, Ctrl), new("perf next", "F4", 0x73), new("overlay", "F6", 0x75),
        new("language next", "F7", 0x76), new("font pick", "F8", 0x77), new("font next", "Shift+F8", 0x77, Shift), new("reload", "F9", 0x78),
        new("layout", "F10", 0x79), new(nameof(UiText.CFind), "Ctrl+F", 'F', Ctrl), new(nameof(UiText.CFindNext), "Ctrl+G", 'G', Ctrl),
        new(nameof(UiText.CFindPrevious), "Ctrl+Shift+G", 'G', Ctrl | Shift), new(nameof(UiText.CCopy), "Ctrl+C", 'C', Ctrl),
        new(nameof(UiText.CClear), "Ctrl+L", 'L', Ctrl), new("vars", "Ctrl+E", 'E', Ctrl), new("mute", "Ctrl+M", 'M', Ctrl)];
    private static readonly Dictionary<string, string> Captions = Keys.ToDictionary(k => k.Id, k => "\t" + k.Caption, StringComparer.Ordinal);
    public static string Caption(ConsoleMenuItem item) => item.Text + Captions.GetValueOrDefault(item.Id);

    public static ConsoleMenuItem[] Build(ConsoleLocale ui, DebugStatus? snapshot, bool scroll, bool wrap)
    {
        var p = snapshot?.Player; var sep = ConsoleMenuItem.Separator;
        ConsoleMenuItem Menu(UiText id, params ConsoleMenuItem[] items) => new(id.ToString(), ui[id], Items: items, Enabled: items.Any(i => i.Enabled));
        ConsoleMenuItem Local(UiText id, bool enabled = true, bool check = false) => new(id.ToString(), ui[id], Enabled: enabled, Checked: check);
        ConsoleMenuItem Cmd(UiText id, string command, bool check = false, bool? enabled = null) => new(command, ui[id], command, enabled ?? p is not null, check);
        static ConsoleMenuItem Radio(string label, string command, bool check, bool enabled) => new(command, label, command, enabled, check, true);
        static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        ConsoleMenuItem Levels(UiText id, string cmd, LogLevel? selected) => Menu(id, [.. Enum.GetValues<LogLevel>().Select(l =>
        {
            string s = l.ToString().ToLowerInvariant(); return Radio(s, cmd + " " + s, l == selected, selected is not null);
        })]);
        int[] presets = [30, 60, 120, 144, 240, 0];
        var caps = presets.Select(n => Radio(n switch { 0 => ui[UiText.CUnlimited], 30 => ui[UiText.PsPowerSaving], _ => N(n) }, "fps " + (n == 0 ? "unlimited" : N(n)), p?.FrameCap == n, p is not null)).ToList();
        if (p is not null && !presets.Contains(p.FrameCap)) caps.Add(new("custom-cap", ui.Format(UiText.CCustom, p.FrameCap), Enabled: false, Checked: true, Radio: true));
        var languages = new List<ConsoleMenuItem> { Radio(ui[UiText.COriginal], "language original", p is { Language: null }, p is not null) };
        if (p is not null) languages.AddRange(p.Languages.Select(l => Radio(LocalizationOverlay.LanguageLabel(l, ui, true).Replace("&", "&&", StringComparison.Ordinal),
            "language " + CompletionWord.Quote(l.Language), string.Equals(p.Language, l.Language, StringComparison.OrdinalIgnoreCase), !l.Missing)));
        var recent = p?.Recent.Take(10).Select(g => new ConsoleMenuItem("recent:" + g.Path, g.Title.Replace("&", "&&", StringComparison.Ordinal), "open " + CompletionWord.Quote(g.Path, true)) { OpenTitle = g.Title }).ToArray();
        var assets = p?.AssetPacks.Length > 0
            ? p.AssetPacks.Select((pack, i) => new ConsoleMenuItem($"asset:{pack.Id}", $"{i + 1}: {pack.Id.Replace("&", "&&", StringComparison.Ordinal)}", Items:
                [new($"asset-path:{pack.Id}", LocalizationOverlay.ShortPath(pack.Directory, 48).Replace("&", "&&", StringComparison.Ordinal), Enabled: false),
                 new($"asset-remove:{pack.Id}", ui[UiText.AssetsRemoveItem], "assets remove " + CompletionWord.Quote(pack.Id, true))])).ToArray()
            : [Local(UiText.AssetsEmpty, false)];
        bool external = p?.Languages.Any(l => StringComparer.OrdinalIgnoreCase.Equals(l.Language, p.Language) && l.Source != null) == true;
        var cache = CacheBudgets.Tiers.Select(n => Radio(CacheBudgets.Label(ui, n, true), "cache " + N(n), p?.Budgets.Tier == n, p is not null)).ToList();
        if (p?.Budgets is { Tier: null } b)
            cache.Add(new("custom-cache", ui.Format(UiText.PsCustomCache, N((double)b.Image / CacheBudgets.MiB), N((double)b.Texture / CacheBudgets.MiB),
                N((double)b.Audio / CacheBudgets.MiB), N((double)b.Atlas / CacheBudgets.MiB)), Enabled: false, Checked: true, Radio: true));
        var idle = new[] { (10, UiText.CacheTen), (30, UiText.CacheThirty), (60, UiText.CacheMinute), (300, UiText.CacheFiveMinutes), (0, UiText.CacheNever) }
            .Select(i => Radio(ui[i.Item2], "cache idle " + (i.Item1 == 0 ? "off" : N(i.Item1)), p?.IdleSeconds == i.Item1, p is not null)).ToList();
        if (p is not null && !idle.Any(i => i.Checked)) idle.Add(new("custom-idle", ui.Format(UiText.CCustom, CacheBudgets.IdleLabel(ui, p.IdleSeconds)), Enabled: false, Checked: true, Radio: true));
        var record = p?.RecordingLeft is int left ? new ConsoleMenuItem("record", ui.Format(UiText.PsStop, left) + "\tperf record stop", "perf record stop")
            : new ConsoleMenuItem("record", ui[UiText.PsRecord] + "\tperf record 30", "perf record 30", p is not null);
        bool standard = snapshot is { FileLevel: LogLevel.Info, RayLevel: LogLevel.Info }, quiet = snapshot is { FileLevel: LogLevel.Warn, RayLevel: LogLevel.Warn };
        bool logLevels = snapshot?.RayLevel is not null;
        var volume = new List<ConsoleMenuItem> { Radio(ui[UiText.PsRecommended], "filelevel info", standard, logLevels) with { Id = "log-standard", SecondCommand = "raylevel info" },
            Radio(ui[UiText.PsQuiet], "filelevel warn", quiet, logLevels) with { Id = "log-quiet", SecondCommand = "raylevel warn" } };
        if (logLevels && !standard && !quiet) volume.Add(new("custom-log", ui.Format(UiText.PsCustomLog, snapshot!.FileLevel.ToString().ToLowerInvariant(), snapshot.RayLevel!.Value.ToString().ToLowerInvariant()), Enabled: false, Checked: true, Radio: true));
        var help = new List<ConsoleMenuItem>
        {
            Cmd(UiText.CCommands, "help", enabled: true),
            Menu(UiText.CUiLanguage, Radio(ui[UiText.CChinese], "lang zh", snapshot?.InterfaceLanguage == "zh", true),
                Radio(ui[UiText.CEnglish], "lang en", snapshot?.InterfaceLanguage == "en", true))
        };
        if (OperatingSystem.IsWindows())
        {
            var theme = snapshot?.Theme ?? UiTheme.Mode;
            help.Add(Menu(UiText.ThemeMenu, Radio(ui[UiText.ThemeAutoMenu], "theme auto", theme == UiThemeMode.Auto, true),
                Radio(ui[UiText.ThemeLightMenu], "theme light", theme == UiThemeMode.Light, true),
                Radio(ui[UiText.ThemeDarkMenu], "theme dark", theme == UiThemeMode.Dark, true)));
        }
        return [Menu(UiText.CFile, Local(UiText.PathOpen, p is not null), Menu(UiText.PathRecent, recent is { Length: > 0 } ? recent : [Local(UiText.PathEmpty, false)]) with { Enabled = p is not null },
                new("snapshot", ui[UiText.SnapMenu] + "\tsnapshot", "snapshot", p is not null), sep,
                 Cmd(UiText.CShot, "shot"), Local(UiText.PathShotAs, p is not null), Local(UiText.CShotFolder, p is not null), Local(UiText.CSaveFolder, p is not null),
                 new(nameof(UiText.SaveLocMenu), ui[UiText.SaveLocMenu] + "\tsavedir", "savedir edit", p is not null),
                Local(UiText.CLogFile, snapshot?.LogPath is not null), Local(UiText.CLogFolder, snapshot?.LogPath is not null), sep, Local(UiText.CHide), Cmd(UiText.CQuit, "quit")),
            Menu(UiText.CGame, Cmd(UiText.CFull, "full", p?.Fullscreen == true),
                Menu(UiText.CSize, [.. WindowSizing.Scales.Select(s => Radio(N(s * 100) + "%", "scale " + N(s), p is not null && Math.Abs(p.Scale - s) < .00001, p is not null)),
                    sep, Cmd(UiText.CLarger, "scale +"), Cmd(UiText.CSmaller, "scale -")]),
                Menu(UiText.CSpeed, [.. new[] { .25, .5, 1, 2, 4, 8 }.Select(s => Radio(N(s) + "×", "speed " + N(s), p?.Speed == s && p.SpeedIsMax == false, p is not null)),
                    Radio(ui.Chinese ? ui[UiText.SpeedMax] + " (max)" : ui[UiText.SpeedMax], "speed max", p?.SpeedIsMax == true, p is not null),
                    ..(p is { SpeedIsMax: false } && p.Speed is not (.25 or .5 or 1 or 2 or 4 or 8)
                        ? [new("custom-speed", ui.Format(UiText.SpeedCustomItem, N(p.Speed)), Enabled: false, Checked: true, Radio: true)]
                        : Array.Empty<ConsoleMenuItem>()),
                    ConsoleMenuItem.Separator, new("speed edit", ui[UiText.SpeedCustomMenu], "speed edit", p is not null)]),
                 AudioMenu(ui, p),
                 Menu(UiText.CCap, [.. caps]), Cmd(UiText.CVsync, p?.Vsync == true ? "vsync off" : "vsync on", p?.Vsync == true) with { Id = nameof(UiText.CVsync) },
                Cmd(UiText.PsMinimized, p?.MinimizedCap == true ? "minimized off" : "minimized on", p?.MinimizedCap == true) with { Id = nameof(UiText.PsMinimized) },
                Cmd(UiText.MemSaver, p?.MemorySaver == true ? "memsaver off" : "memsaver on", p?.MemorySaver == true) with { Id = nameof(UiText.MemSaver) },
                Menu(UiText.PsCache, [.. cache, sep, Menu(UiText.CacheIdle, [.. idle]), sep, new("cache edit", ui[UiText.CacheEdit] + "\tcache edit", "cache edit", p is not null),
                     new("cache", ui[UiText.PsShowCache] + "\tcache", "cache", p is not null), Cmd(UiText.GcCollect, "gc")]),
                Menu(UiText.CPerf, Radio(ui[UiText.COff], "perf off", p?.Perf == PerformancePage.Off, p is not null), Radio(ui[UiText.CFrames], "perf 1", p?.Perf == PerformancePage.Frames, p is not null),
                    Radio("VM", "perf 2", p?.Perf == PerformancePage.Vm, p is not null), Radio(ui[UiText.CRuntime], "perf 3", p?.Perf == PerformancePage.Runtime, p is not null), sep, Cmd(UiText.CNextPage, "perf next"),
                    sep, record, Local(UiText.PsFolder, p is not null))),
            Menu(UiText.CLocalization, Cmd(UiText.COverlay, "overlay", p?.Overlay == true), Menu(UiText.CLanguage, [.. languages, sep, Cmd(UiText.CNextLanguage, "language next")]),
                Local(UiText.PathAddMenu, p is not null), Cmd(UiText.PathRemoveMenu, "language remove", enabled: external), sep,
                Menu(UiText.AssetsMenu, [..assets, ConsoleMenuItem.Separator,
                    new(nameof(UiText.AssetsAddMenu), ui[UiText.AssetsAddMenu], Enabled: p is not null),
                    Cmd(UiText.AssetsClearMenu, "assets clear", enabled: p is { AssetPacks.Length: > 0 })]), sep,
                Cmd(UiText.CFont, "font pick"), Cmd(UiText.CNextFont, "font next"), Cmd(UiText.CDefaultFont, "font default"),
                Menu(UiText.SizeMenu, Cmd(UiText.SizeUp, "fontscale +5", enabled: p is { FontScale: < 200 }), Cmd(UiText.SizeDown, "fontscale -5", enabled: p is { FontScale: > 50 }),
                    Cmd(UiText.SizeReset, "fontscale reset", enabled: p is { FontScale: not 100 })) with { Text = ui.Format(UiText.SizeMenu, p?.FontScale ?? 100) },
                 Cmd(UiText.CReload, "reload"), Cmd(UiText.CLayout, "layout", p?.Layout == true)),
            Menu(UiText.CLog, Menu(UiText.PsVolume, [.. volume]), Levels(UiText.CDisplayLevel, "level", snapshot?.View.Minimum),
                Menu(UiText.CSource, [Radio(ui[UiText.CAll], "filter all", snapshot is { View.Source: null }, snapshot is not null), .. Enum.GetValues<LogSource>().Select(s =>
                    Radio(s.ToString(), "filter " + s, snapshot?.View.Source == s, snapshot is not null))]), Levels(UiText.CFileLevel, "filelevel", snapshot?.FileLevel), Levels(UiText.CRayLevel, "raylevel", snapshot?.RayLevel),
                Cmd(UiText.CTrace, snapshot?.Trace == true ? "trace off" : "trace on", snapshot?.Trace == true, snapshot is not null) with { Id = nameof(UiText.CTrace) }, sep,
                Local(UiText.CFind), Local(UiText.CFindNext), Local(UiText.CFindPrevious), sep, Local(UiText.CCopy), Local(UiText.CCopyAll), Local(UiText.CClear), Local(UiText.CScroll, check: scroll), Local(UiText.CWrap, check: wrap)),
            Menu(UiText.CTools, Cmd(UiText.CInspector, "vars", enabled: snapshot?.CanInspect == true),
                new(nameof(UiText.AgentMenu), ui[UiText.AgentMenu] + "\tagent", "agent", snapshot?.Player is not null)),
            Menu(UiText.CHelp, [.. help])];
    }

    private static ConsoleMenuItem AudioMenu(ConsoleLocale ui, DebugPlayerStatus? p)
    {
        int volume = p?.MasterVolume ?? 100;
        bool muted = p?.Muted == true;
        var items = new List<ConsoleMenuItem>
        {
            new("mute", ui[UiText.AudioMute], "mute", p is not null, muted),
            ConsoleMenuItem.Separator
        };
        int[] presets = [100, 75, 50, 25];
        foreach (int preset in presets)
            items.Add(new($"volume {preset}", preset + "%", $"volume {preset}", p is not null, !muted && volume == preset, Radio: true));
        if (p is not null && !muted && !presets.Contains(volume))
            items.Add(new("custom-audio", ui.Format(UiText.CCustom, volume + "%"), Enabled: false, Checked: true, Radio: true));
        items.Add(ConsoleMenuItem.Separator);
        items.Add(new("volume +10", ui[UiText.AudioUp], "volume +10", p is not null && (muted || volume < 100)));
        items.Add(new("volume -10", ui[UiText.AudioDown], "volume -10", p is not null && volume > 0));
        items.Add(new("volume reset", ui[UiText.AudioReset], "volume reset", p is not null && (muted || volume != 100)));
        string title = muted ? ui[UiText.AudioMenuMuted] : ui.Format(UiText.AudioMenu, volume);
        return new(nameof(UiText.AudioMenu), title, Items: [.. items], Enabled: p is not null);
    }

    public static ConsoleMenuItem[] Context(ConsoleLocale ui, bool selection, bool scroll, bool wrap, bool hasFile)
    {
        ConsoleMenuItem Item(UiText id, bool enabled = true, bool check = false) => new(id.ToString(), ui[id], Enabled: enabled, Checked: check);
        return [Item(UiText.CCopy, selection), Item(UiText.CSelectAll), Item(UiText.CFindSelection, selection), ConsoleMenuItem.Separator,
            Item(UiText.CClear), Item(UiText.CScroll, check: scroll), Item(UiText.CWrap, check: wrap), ConsoleMenuItem.Separator, Item(UiText.CLogFolder, hasFile)];
    }
}
