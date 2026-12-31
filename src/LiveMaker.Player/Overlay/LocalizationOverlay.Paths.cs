using LiveMaker.Core.Localization;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Overlay;

public sealed partial class LocalizationOverlay
{
    internal DialogSlot Dialogs { get; init; } = new();
    internal Win32PathDialogs? PathDialogs { get; init; }
    internal Func<ConsoleLocale, string, string?>? ChooseTranslation { get; init; }
    internal Action<string, bool>? FeedbackLog { get; init; }
    internal bool ShowToasts { get; init; }
    internal TimeProvider FeedbackTime { get; init; } = TimeProvider.System;
    internal bool ChoosingPath => OperatingSystem.IsWindows() && PathDialogs?.Pending == true;
    internal bool DialogOpen => ChoosingFont || Dialogs.Busy;
    internal bool HasActiveToast => toast is { } current && FeedbackTime.GetElapsedTime(current.Started).TotalMilliseconds < 3000;
    internal string GameDirectory => files.GameDirectory;
    internal string? CurrentSource => session.Sources.Find(Language)?.Source;
    private (string Text, bool Error, long Started)? toast;
    private (string Text, bool Error, float Scale, float Top) toastKey;
    private PresentationItem[]? toastItems;
    private (string Path, bool Missing, bool Chinese, float Width, float Scale) sourceKey;
    private string? sourceLabel;

    internal void Notify(string message, bool error = false, string? shortMessage = null)
    {
        FeedbackLog?.Invoke(message, error);
        ShowToast(shortMessage ?? message, error);
    }
    internal void ShowToast(string message, bool error = false)
    {
        if (ShowToasts) toast = (message, error, FeedbackTime.GetTimestamp());
    }

    internal string AddTranslation(string path, bool commandReply = false)
    {
        var ui = PickerLocale;
        try
        {
            session.Discover(); // An on-disk built-in package may have appeared since F6 opened.
            var added = session.Sources.Add(path) ?? throw new FormatException(ui.Format(UiText.PathNoPackages, Path.GetFileName(Path.TrimEndingDirectorySeparator(path))));
            languages = session.Sources.Languages; ApplyAction("language", added.First.Language);
            string Message(string name) => added.Added > 1 ? ui.Format(UiText.PathLoadedMany, added.Added, name) : ui.Format(added.Added == 0 ? UiText.PathSwitched : UiText.PathLoaded, name);
            var location = added.First.Source ?? added.First.Directory;
            var reply = Message($"{added.First.Language} · {added.First.DisplayName}" + ui.Select($" ({location})", $"（{location}）"));
            Notify(Message(added.First.DisplayName)); if (!commandReply) FeedbackLog?.Invoke(reply, false); return reply;
        }
        catch (Exception e) when (TranslationSources.IsSourceError(e) || e is FormatException)
        {
            string reason = e is FormatException ? e.Message : ui.Format(UiText.PathBadPackage, e.Message.Split(['\r', '\n'], 2)[0]);
            Notify(reason, true); throw new FormatException(reason, e);
        }
    }

    internal string RemoveTranslation(string? id)
    {
        var ui = PickerLocale;
        var entry = session.Sources.Find(id ?? Language);
        if (id is not null && entry is null) throw new FormatException(ui.Format(UiText.LanguageMissing, id));
        if (entry?.Source is not { } source) throw new FormatException(ui[UiText.PathFixed]);
        bool active = StringComparer.OrdinalIgnoreCase.Equals(CurrentSource, source);
        if (active) { CloseFontPicker(); launchFont = null; }
        session.RemoveSource(source, vm); languages = session.Discover();
        if (active) { ApplyFont(); signature = Signature(); }
        if (row == 5 && CurrentSource is null) row = 4;
        settings?.Remember(session, active);
        var reply = ui.Format(UiText.PathRemoved, source); Notify(reply, shortMessage: ui.Format(UiText.PathRemoved, ShortPath(source, 48))); return reply;
    }

    internal string ListSources() => string.Join('\n', new[] { session.Sources.BuiltIn }.Concat(session.Sources.External).Select((s, i) =>
        $"{i + 1}. {s} — " + (i == 0 ? PickerLocale[UiText.PathBuiltIn] : !Directory.Exists(s) ? PickerLocale[UiText.PathMissing].Trim(' ', '(', ')', '（', '）') :
            PickerLocale.Format(UiText.PathPackageCount, languages.Count(l => StringComparer.OrdinalIgnoreCase.Equals(l.Source, s))))));

    internal static string LanguageLabel(AvailableLanguage l, ConsoleLocale ui, bool compact) =>
        $"{l.Language} · {l.DisplayName}" + (l.Source is { } s ? " — " + (compact ? ShortPath(s, 40) : s) : "") + (l.Missing ? ui[UiText.PathMissing] : "");

    // Preserve the drive/share and the leaf, preferring the last two components over intermediate directories.
    internal static string ShortPath(string path, int max)
    {
        if (path.Length <= max) return path;
        char slash = path.Contains('\\', StringComparison.Ordinal) ? '\\' : '/'; string root = Path.GetPathRoot(path) ?? "";
        var parts = path[root.Length..].Split(slash, StringSplitOptions.RemoveEmptyEntries);
        if (root.Length + 3 >= max) root = root[..Math.Min(4, root.Length)];
        string prefix = root + "…" + slash, tail = string.Join(slash, parts.TakeLast(2));
        if (prefix.Length + tail.Length > max) return prefix + tail[^Math.Min(tail.Length, Math.Max(1, max - prefix.Length))..];
        bool first = parts.Length > 3 && prefix.Length + parts[0].Length + 1 + tail.Length <= max;
        if (first) prefix = root + parts[0] + slash + "…" + slash;
        for (int i = parts.Length - 3; i > (first ? 1 : 0) && prefix.Length + parts[i].Length + 1 + tail.Length <= max; i--) tail = parts[i] + slash + tail;
        return prefix + tail;
    }
    private string SourceLabel(AvailableLanguage? language)
    {
        var ui = PickerLocale;
        if (language is null) return ui[UiText.PathOriginal];
        string path = language.Source != null || files.HasTranslationsOverride ? language.Directory : Path.Combine(ui[UiText.PathBuiltInDir], "translations", language.Name);
        var key = (path, language.Missing, ui.Chinese, PanelWidth, text.OutputScale);
        if (sourceKey == key && sourceLabel != null) return sourceLabel;
        sourceKey = key;
        string Format(int n) => ui.Format(UiText.PathSource, ShortPath(path, n)) + (language.Missing ? ui[UiText.PathMissing] : "");
        float Width(string s) => new TextLayout(fonts).Layout([new TextRun(s, new() { FontFamily = "Microsoft YaHei UI", Size = 14 })],
            new(PanelWidth, OutputScale: text.OutputScale) { Wrap = false }).Lines[0].Width;
        int lo = Math.Min(6, path.Length), hi = path.Length;
        while (lo < hi) { int mid = (lo + hi + 1) / 2; if (Width(Format(mid)) <= PanelWidth - 28) lo = mid; else hi = mid - 1; }
        return sourceLabel = Format(lo);
    }
    private void OpenPathPicker()
    {
        if (Dialogs.RaiseIfBusy()) return;
        try
        {
            if (OperatingSystem.IsWindows()) PathDialogs?.Request(new(PathPurpose.Translation, PickerLocale.Chinese, GameDirectory));
            else if (ChooseTranslation?.Invoke(PickerLocale, GameDirectory) is { } path) TryAddTranslation(path);
        }
        catch (Exception e) { Notify(PickerLocale.Format(UiText.Failure, e.Message), true); }
    }
    private void DrainPathResult()
    {
        if (!OperatingSystem.IsWindows() || PathDialogs is null || !PathDialogs.Take(out var result)) return;
        if (result?.Error is { } error) Notify(PickerLocale.Format(UiText.Failure, error), true);
        if (result?.Path is { } path) TryAddTranslation(path);
    }
    internal void TryAddTranslation(string path) { try { AddTranslation(path); } catch (FormatException) { /* AddTranslation already reported it. */ } }

    private void ComposeToasts(List<PresentationItem> items, float top)
    {
        if (toast is not { } t) return;
        long left = 3000 - (long)FeedbackTime.GetElapsedTime(t.Started).TotalMilliseconds;
        if (left <= 0) { toast = null; toastItems = null; return; }
        var key = (t.Text, t.Error, text.OutputScale, top);
        if (toastItems is null || toastKey != key)
        {
            toastKey = key; toastItems = MakeBanner(t.Text, top, t.Error ? new(255, 133, 128) : TextColor.White, wrap: true);
        }
        foreach (var item in toastItems) items.Add(left >= 300 ? item : item with { Alpha = left * 255 / 300 });
    }
}
