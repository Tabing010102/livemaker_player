using System.Globalization;

namespace LiveMaker.Player.Diagnostics;

internal sealed record ConsoleMenuItem(string Id, string Text, string? Command = null, bool Enabled = true, bool Checked = false,
    bool Radio = false, ConsoleMenuItem[]? Items = null)
{
    public static readonly ConsoleMenuItem Separator = new("-", "", Enabled: false);
}

/// <summary>Virtual keys, captions and native command IDs share one binding (F3 remains the shared toggle).</summary>
internal sealed record ConsoleKey(string Id, string Caption, ushort Key, byte Modifiers = 0);

internal static class ConsoleMenu
{
    private const byte Shift = 4, Ctrl = 8;
    public static readonly ConsoleKey[] Keys = [new("shot", "F12", 0x7b), new(nameof(UiText.CHide), "F3", 0x72), new("full", "F11", 0x7a),
        new("scale +", "Ctrl+=", 0xbb, Ctrl), new("scale -", "Ctrl+-", 0xbd, Ctrl), new("perf next", "F4", 0x73), new("overlay", "F6", 0x75),
        new("language next", "F7", 0x76), new("font pick", "F8", 0x77), new("font next", "Shift+F8", 0x77, Shift), new("reload", "F9", 0x78),
        new("layout", "F10", 0x79), new(nameof(UiText.CFind), "Ctrl+F", 'F', Ctrl), new(nameof(UiText.CFindNext), "Ctrl+G", 'G', Ctrl),
        new(nameof(UiText.CFindPrevious), "Ctrl+Shift+G", 'G', Ctrl | Shift), new(nameof(UiText.CCopy), "Ctrl+C", 'C', Ctrl),
        new(nameof(UiText.CClear), "Ctrl+L", 'L', Ctrl), new("vars", "Ctrl+E", 'E', Ctrl)];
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
        var caps = presets.Select(n => Radio(n == 0 ? ui[UiText.CUnlimited] : N(n), "fps " + (n == 0 ? "unlimited" : N(n)), p?.FrameCap == n, p is not null)).ToList();
        if (p is not null && !presets.Contains(p.FrameCap)) caps.Add(new("custom-cap", ui.Format(UiText.CCustom, p.FrameCap), Enabled: false, Checked: true, Radio: true));
        var languages = new List<ConsoleMenuItem> { Radio(ui[UiText.COriginal], "language original", p is { Language: null }, p is not null) };
        if (p is not null) languages.AddRange(p.Languages.Select(l => Radio((l.Language + " · " + l.DisplayName).Replace("&", "&&", StringComparison.Ordinal),
            "language " + CompletionWord.Quote(l.Language), string.Equals(p.Language, l.Language, StringComparison.OrdinalIgnoreCase), true)));
        return [Menu(UiText.CFile, Cmd(UiText.CShot, "shot"), Local(UiText.CShotFolder, p is not null), Local(UiText.CSaveFolder, p is not null),
                Local(UiText.CLogFile, snapshot?.LogPath is not null), Local(UiText.CLogFolder, snapshot?.LogPath is not null), sep, Local(UiText.CHide), Cmd(UiText.CQuit, "quit")),
            Menu(UiText.CGame, Cmd(UiText.CFull, "full", p?.Fullscreen == true),
                Menu(UiText.CSize, [.. WindowSizing.Scales.Select(s => Radio(N(s * 100) + "%", "scale " + N(s), p is not null && Math.Abs(p.Scale - s) < .00001, p is not null)),
                    sep, Cmd(UiText.CLarger, "scale +"), sep, Cmd(UiText.CSmaller, "scale -")]),
                Menu(UiText.CSpeed, [.. new[] { .25, .5, 1, 2, 4 }.Select(s => Radio(N(s) + "×", "speed " + N(s), p?.Speed == s, p is not null))]),
                Menu(UiText.CCap, [.. caps]), Cmd(UiText.CVsync, p?.Vsync == true ? "vsync off" : "vsync on", p?.Vsync == true) with { Id = nameof(UiText.CVsync) },
                Menu(UiText.CPerf, Radio(ui[UiText.COff], "perf off", p?.Perf == PerformancePage.Off, p is not null), Radio(ui[UiText.CFrames], "perf 1", p?.Perf == PerformancePage.Frames, p is not null),
                    Radio("VM", "perf 2", p?.Perf == PerformancePage.Vm, p is not null), Radio(ui[UiText.CRuntime], "perf 3", p?.Perf == PerformancePage.Runtime, p is not null), sep, Cmd(UiText.CNextPage, "perf next"))),
            Menu(UiText.CLocalization, Cmd(UiText.COverlay, "overlay", p?.Overlay == true), Menu(UiText.CLanguage, [.. languages, sep, Cmd(UiText.CNextLanguage, "language next")]),
                Cmd(UiText.CFont, "font pick"), Cmd(UiText.CNextFont, "font next"), Cmd(UiText.CDefaultFont, "font default"), Cmd(UiText.CReload, "reload"), Cmd(UiText.CLayout, "layout", p?.Layout == true)),
            Menu(UiText.CLog, Levels(UiText.CDisplayLevel, "level", snapshot?.View.Minimum),
                Menu(UiText.CSource, [Radio(ui[UiText.CAll], "filter all", snapshot is { View.Source: null }, snapshot is not null), .. Enum.GetValues<LogSource>().Select(s =>
                    Radio(s.ToString(), "filter " + s, snapshot?.View.Source == s, snapshot is not null))]), Levels(UiText.CFileLevel, "filelevel", snapshot?.FileLevel), Levels(UiText.CRayLevel, "raylevel", snapshot?.RayLevel),
                Cmd(UiText.CTrace, snapshot?.Trace == true ? "trace off" : "trace on", snapshot?.Trace == true, snapshot is not null) with { Id = nameof(UiText.CTrace) }, sep,
                Local(UiText.CFind), Local(UiText.CFindNext), Local(UiText.CFindPrevious), sep, Local(UiText.CCopy), Local(UiText.CCopyAll), Local(UiText.CClear), Local(UiText.CScroll, check: scroll), Local(UiText.CWrap, check: wrap)),
            Menu(UiText.CTools, Cmd(UiText.CInspector, "vars", enabled: snapshot?.CanInspect == true)), Menu(UiText.CHelp, Cmd(UiText.CCommands, "help", enabled: true),
                Menu(UiText.CUiLanguage, Radio(ui[UiText.CChinese], "lang zh", snapshot?.InterfaceLanguage == "zh", true), Radio(ui[UiText.CEnglish], "lang en", snapshot?.InterfaceLanguage == "en", true)))];
    }

    public static ConsoleMenuItem[] Context(ConsoleLocale ui, bool selection, bool scroll, bool wrap, bool hasFile)
    {
        ConsoleMenuItem Item(UiText id, bool enabled = true, bool check = false) => new(id.ToString(), ui[id], Enabled: enabled, Checked: check);
        return [Item(UiText.CCopy, selection), Item(UiText.CSelectAll), Item(UiText.CFindSelection, selection), ConsoleMenuItem.Separator,
            Item(UiText.CClear), Item(UiText.CScroll, check: scroll), Item(UiText.CWrap, check: wrap), ConsoleMenuItem.Separator, Item(UiText.CLogFolder, hasFile)];
    }
}
