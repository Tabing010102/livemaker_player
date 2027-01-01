using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Input;
using Raylib_cs;

namespace LiveMaker.Player.Overlay;

public sealed record LocalizationAction(long TimeMs, string Action, string? Value = null);

/// <summary>Independent player UI; consumes its own keys before SceneInput sees them.</summary>
public sealed partial class LocalizationOverlay : IDisposable
{
    private readonly TranslationSession session;
    private readonly GameFileSystem files;
    private readonly LmVm vm;
    private readonly FontProvider fonts;
    private readonly VmTextMeasurer text;
    private readonly SystemFontCatalog catalog;
    private string[]? fontNames;
    private readonly Dictionary<string, string?> selectedFonts = new(StringComparer.OrdinalIgnoreCase);
    private string? launchFont;
    private readonly int? launchScale;
    private readonly Dictionary<string, int> selectedScales = new(StringComparer.OrdinalIgnoreCase);
    internal int FontScale => text.FontScale;
    private int SelectedScale => selectedScales.TryGetValue(Language ?? "", out int value) ? value : launchScale ?? settings?.GetScale(Language ?? "") ?? 100;
    private readonly Queue<LocalizationAction> actions;
    private readonly Action<string> diagnostic;
    private IReadOnlyList<AvailableLanguage> languages;
    private readonly bool synchronousPoll;
    private LocalizationRoots.Digest signature;
    private LocalizationWatch? watch;
    private long nextPoll, watchedRevision;
    private bool disposed;
    internal int WatcherCount => watch?.WatcherCount ?? 0;
    private int row;
    private readonly HashSet<int> swallowedKeys = [];
    private bool blockedFrame;
    private Vector2 mouse;
    private bool mouseInside;
    public bool Visible { get; private set; }
    private FontPicker? picker;
    private ConsoleLocale? pickerLocale;
    internal ConsoleLocale PickerLocale { get => pickerLocale ??= ConsoleLocale.Create(); init => pickerLocale = value; }
    private bool ChoosingFont => picker is not null || dialogModel is not null;
    public bool BlocksGameInput => Visible || ChoosingFont || ChoosingPath || blockedFrame;
    public bool DebugLayout { get; private set; }
    public static PlayerInput EmptyInput { get; } = new(Vector2.Zero, false, false, false, false, 0, [], [], [], "", "", 0);
    public List<string> Changes { get; } = [];
    public List<string> Warnings { get; } = [];

    public LocalizationOverlay(TranslationSession session, GameFileSystem files, LmVm vm, FontProvider fonts, VmTextMeasurer text,
        SystemFontCatalog catalog, string? initialFont = null, IEnumerable<LocalizationAction>? actions = null, Action<string>? diagnostic = null,
        bool synchronousPoll = true)
        : this(session, files, vm, fonts, text, catalog, initialFont, actions, diagnostic, null, null, synchronousPoll: synchronousPoll) { }

    internal LocalizationOverlay(TranslationSession session, GameFileSystem files, LmVm vm, FontProvider fonts, VmTextMeasurer text,
        SystemFontCatalog catalog, string? initialFont, IEnumerable<LocalizationAction>? actions, Action<string>? diagnostic,
        PlayerFontSettings? settings, Func<ConcurrentQueue<FontDialogEvent>, IFontDialog>? dialogFactory, int? initialScale = null,
        bool synchronousPoll = true)
    {
        this.session = session; this.files = files; this.vm = vm; this.fonts = fonts; this.text = text;
        this.catalog = catalog; this.settings = settings; this.dialogFactory = dialogFactory; launchScale = initialScale;
        this.synchronousPoll = synchronousPoll;
        this.diagnostic = diagnostic ?? Console.Error.WriteLine;
        languages = session.Discover();
        this.actions = new((actions ?? []).OrderBy(a => a.TimeMs));
        if (settings is null) selectedFonts[session.Language ?? ""] = initialFont;
        else launchFont = initialFont;
        ApplyFont(); CollectWarnings(); ResetSignature();
    }

    public PlayerInput Update(PlayerInput input, long now)
    {
        mouse = input.Mouse; mouseInside = input.MouseInside;
        bool wasPath = ChoosingPath, wasVisible = Visible || ChoosingFont || wasPath, wasNative = dialogModel is not null;
        while (actions.TryPeek(out var action) && now >= action.TimeMs) { actions.Dequeue(); Perform(action.Action, action.Value); }
        DrainDialogEvents(); DrainPathResult();
        var dialog = picker;
        if (wasPath || ChoosingPath)
        {
            if (OperatingSystem.IsWindows() && ChoosingPath)
            {
                PathDialogs!.TranslationLocale(PickerLocale.Chinese);
                if (input.PressedKeys.Contains((int)KeyboardKey.Escape)) PathDialogs!.CancelRequest();
                else if (input.LeftPressed || input.RightPressed || input.PressedKeys.Any(k => k is (int)KeyboardKey.Enter or (int)KeyboardKey.F6 or (int)KeyboardKey.F8)) PathDialogs!.Foreground();
            }
        }
        else if (wasNative || dialogModel is not null)
        {
            if (dialogModel is not null)
            {
                if (input.PressedKeys.Contains((int)KeyboardKey.Escape)) CloseFontPicker();
                else if (input.PressedKeys.Contains((int)KeyboardKey.F7)) Perform("language", NextLanguage(1));
                else if (input.PressedKeys.Contains((int)KeyboardKey.F9)) Perform("reload");
                else if (input.PressedKeys.Contains((int)KeyboardKey.F8) || input.LeftPressed || input.RightPressed) nativeDialog!.Raise();
            }
        }
        else if (dialog is not null)
        {
            if (input.PressedKeys.Contains((int)KeyboardKey.F7)) Perform("language", NextLanguage(1));
            else if (input.PressedKeys.Contains((int)KeyboardKey.F9)) Perform("reload");
            else dialog.Input(input, choice => Perform("font", choice), CloseFontPicker);
        }
        else foreach (var key in input.PressedKeys)
        {
            switch ((KeyboardKey)key)
            {
                case KeyboardKey.F6: Visible = !Visible; break;
                case KeyboardKey.F7: Perform("language", NextLanguage(1)); break;
                case KeyboardKey.F8 when input.DownKeys.Any(k => k is (int)KeyboardKey.LeftShift or (int)KeyboardKey.RightShift): Perform("font", NextFont(1)); break;
                case KeyboardKey.F8: OpenFontPicker(); break;
                case KeyboardKey.F9: Perform("reload"); break;
                case KeyboardKey.F10: Perform("layout"); break;
                case KeyboardKey.Escape when Visible: Visible = false; break;
                case KeyboardKey.Up when Visible: MoveRow(-1); break;
                case KeyboardKey.Down when Visible: MoveRow(1); break;
                case KeyboardKey.Left or KeyboardKey.Right when Visible && row is 0 or 1 or 3: ActivateRow(key == (int)KeyboardKey.Left ? -1 : 1); break;
                case KeyboardKey.Enter when Visible: ActivateRow(1, enter: true); break;
            }
        }
        if (Visible && !wasNative && !wasPath && dialog is null && !ChoosingFont && !ChoosingPath)
        {
            bool inside = input.MouseInside && input.Mouse.X >= 16 && input.Mouse.X < 16 + PanelWidth && input.Mouse.Y >= 16 && input.Mouse.Y < 386;
            bool close = input.MouseInside && input.Mouse.X >= 16 + PanelWidth - 36 && input.Mouse.X < 16 + PanelWidth - 8 && input.Mouse.Y >= 20 && input.Mouse.Y < 48;
            if (input.MouseInside && !close && input.Mouse.X >= 23 && input.Mouse.X < 9 + PanelWidth && input.Mouse.Y is >= 65 and < 301)
            {
                int hit = (int)((input.Mouse.Y - 65) / 40);
                if ((input.Mouse.Y - 65) % 40 < 36 && RowEnabled(hit))
                {
                    row = hit;
                    if (input.LeftPressed) ActivateRow(1, enter: true);
                }
            }
            if (input.LeftPressed && (close || !inside)) Visible = false;
        }
        PollPackages(now);
        bool blocked = blockedFrame = Visible || wasVisible || ChoosingFont || ChoosingPath;
        var previouslySwallowed = swallowedKeys.ToHashSet();
        swallowedKeys.RemoveWhere(k => !input.DownKeys.Contains(k) && !input.PressedKeys.Contains(k));
        if (blocked) swallowedKeys.UnionWith(input.DownKeys.Concat(input.PressedKeys));
        bool Reserved(int k) => k >= (int)KeyboardKey.F6 && k <= (int)KeyboardKey.F10;
        bool GameKey(int k) => !Reserved(k) && !swallowedKeys.Contains(k) && !previouslySwallowed.Contains(k);
        return input with
        {
            PressedKeys = blocked ? [] : input.PressedKeys.Where(GameKey).ToArray(),
            ReleasedKeys = blocked ? [] : input.ReleasedKeys.Where(GameKey).ToArray(),
            DownKeys = blocked ? [] : input.DownKeys.Where(GameKey).ToArray(),
            MouseInside = !blocked && input.MouseInside, LeftPressed = !blocked && input.LeftPressed,
            LeftReleased = blocked || input.LeftReleased, RightPressed = !blocked && input.RightPressed,
            RightDown = !blocked && input.RightDown, RightReleased = !blocked && input.RightReleased,
            Wheel = blocked ? 0 : input.Wheel, Text = blocked ? "" : input.Text, Composition = blocked ? "" : input.Composition
        };
    }

    public void ApplyInput(SceneInput game, PlayerInput input, long now)
    {
        var filtered = Update(input, now);
        if (BlocksGameInput) game.Suspend(); else game.Apply(filtered, now);
    }

    public void Perform(string action, string? value = null) => Perform(action, value, null);
    private void Perform(string action, string? value, LocalizationRoots.Digest? detected)
    {
        try { ApplyAction(action, value, detected); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException or InvalidOperationException)
        { Warn("l10n: " + ex.Message); }
    }

    // The command port uses the same mutations, but reports errors to its caller.
    internal void ApplyAction(string action, string? value = null) => ApplyAction(action, value, null);
    private void ApplyAction(string action, string? value, LocalizationRoots.Digest? detected)
    {
        switch (action)
        {
            case "language":
                CloseFontPicker(); var previousLanguage = session.Language;
                session.Select(string.IsNullOrEmpty(value) || value == "original" ? null : value, vm);
                if (!string.Equals(previousLanguage, session.Language, StringComparison.OrdinalIgnoreCase)) launchFont = null;
                ApplyFont(); settings?.Remember(session, true); if (!RowEnabled(row)) MoveRow(-1); break;
            case "reload":
                CloseFontPicker(); files.ReloadAssetPacks();
                watchedRevision = files.MediaRevision; // A malformed catalog keeps its current watchers and last successful signature.
                session.Reload(vm); languages = session.Discover(); ApplyFont(reloadFiles: true); break;
            case "font":
                if (value is not null && !HasFont(value)) throw new ArgumentException("Font was not found: " + value);
                CommitFont(value, null); break;
            case "layout": DebugLayout = value is null ? !DebugLayout : value == "on"; break;
            case "menu": Visible = value is null ? !Visible : value == "on"; break;
            default: throw new ArgumentException("Unknown localization action: " + action);
        }
        if (action is "language" or "reload") ResetSignature(detected);
        CollectWarnings();
        string status = $"{session.Package?.Manifest.DisplayName ?? "Original / 原文"} · {text.FontOverride ?? "script font"}";
        Changes.Add($"{vm.Now}ms {action}={value ?? ""}; {status}");
    }
    private void ApplyFont(bool reloadFiles = false)
    {
        fonts.SetFallbacks(session.Package?.Manifest.Fonts ?? [], reloadFiles);
        if (reloadFiles) fontNames = null;
        fonts.LoadPixelFonts(files, vm.Expressions.Encoding.GameEncoding, Warn);
        text.FontOverride = SelectedFont ?? session.Package?.Manifest.Fonts.FirstOrDefault();
        text.SetFontScale(SelectedScale);
        vm.ReflowLocalizedText();
    }
    private void CommitFont(string? choice, int? scale)
    {
        DismissFontPicker(); SetDisplayFont(choice, scale ?? SelectedScale);
        string key = Language ?? "";
        launchFont = null; selectedFonts[key] = choice;
        // Confirming a different font must not accidentally persist an unchanged CLI size override.
        if (scale == launchScale && !selectedScales.ContainsKey(key)) scale = null;
        if (scale is int n) selectedScales[key] = n;
        settings?.Set(key, choice, scale);
    }
    internal void CommitScale(int scale)
    {
        DismissFontPicker(); SetDisplayFont(SelectedFont, scale);
        selectedScales[Language ?? ""] = scale; settings?.SetScale(Language ?? "", scale);
    }
    private void SetDisplayFont(string? choice, int scale)
    {
        var family = choice ?? session.Package?.Manifest.Fonts.FirstOrDefault();
        if (text.FontScale == scale && string.Equals(text.FontOverride, family, StringComparison.OrdinalIgnoreCase)) return;
        text.FontOverride = family; text.SetFontScale(scale); vm.ReflowLocalizedText();
    }
    private void CollectWarnings()
    {
        foreach (var entry in session.Report.Diagnostics) Warn(entry.ToString());
    }
    private void Warn(string message) { if (!Warnings.Contains(message, StringComparer.Ordinal)) { Warnings.Add(message); diagnostic(message); } }
    internal string? Language => session.Language;
    internal IReadOnlyList<AvailableLanguage> Languages => languages;
    internal string? FontOverride => text.FontOverride;
    internal void UseSnapshotFont(string? font, int scale)
    {
        launchFont = null; selectedFonts[Language ?? ""] = font; selectedScales[Language ?? ""] = scale;
        SetDisplayFont(font, scale);
    }
    internal bool HasFont(string name) => catalog.Find(name) is not null;
    internal string? NextLanguage(int direction)
    {
        var choices = new string?[] { null }.Concat(languages.Where(l => !l.Missing).Select(l => l.Language)).ToArray();
        int current = Array.FindIndex(choices, id => StringComparer.OrdinalIgnoreCase.Equals(id, session.Language));
        return choices[(Math.Max(0, current) + direction + choices.Length) % choices.Length];
    }
    private string? SelectedFont => launchFont ?? (selectedFonts.TryGetValue(session.Language ?? "", out var font) ? font :
        selectedFonts[session.Language ?? ""] = settings?.Get(session.Language ?? "", HasFont));
    internal string?[] FontChoices() => new string?[] { null }.Concat((session.Package?.Manifest.Fonts ?? []).Where(HasFont))
        .Concat(fontNames ??= new[] { "Microsoft YaHei", "SimHei", "SimSun", "MS Gothic", "Noto Sans CJK SC" }
            .Concat(catalog.Faces.Select(f => f.Face.Names.First())).Where(HasFont).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
        .Concat(SelectedFont is { } current && HasFont(current) ? [current] : []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    internal string? NextFont(int direction)
    {
        var choices = FontChoices();
        int current = Array.FindIndex(choices, f => string.Equals(f, SelectedFont, StringComparison.OrdinalIgnoreCase));
        return choices[(Math.Max(0, current) + direction + choices.Length) % choices.Length];
    }
    private float PanelWidth => Math.Min(vm.Width - 32, 640);
    private bool HasPathPicker => OperatingSystem.IsWindows() || ChooseTranslation is not null;
    private bool RowEnabled(int i) => i switch { 4 => HasPathPicker, 5 => CurrentSource is not null, _ => true };
    private void MoveRow(int direction) { do row = (row + 6 + direction) % 6; while (!RowEnabled(row)); }
    private void ActivateRow(int direction, bool enter = false)
    {
        switch (row)
        {
            case 0: Perform("language", NextLanguage(direction)); break;
            case 1: if (enter) OpenFontPicker(); else Perform("font", NextFont(direction)); break;
            case 2: Perform("reload"); break; case 3: Perform("layout"); break;
            case 4: OpenPathPicker(); break; case 5 when CurrentSource is not null: RemoveTranslation(null); break;
        }
    }
    private void ResetSignature(LocalizationRoots.Digest? detected = null)
    {
        var roots = LocalizationRoots.Capture(files);
        // Establish the initial baseline while mounting. Automatic reloads reuse the worker's
        // result and verify the handover window in the background after replacing the watchers.
        signature = detected ?? roots.Signature();
        if (!synchronousPoll) Watch(roots, verify: detected.HasValue);
    }

    private void Watch(LocalizationRoots roots, bool verify)
    {
        if (disposed) return;
        watch?.Dispose();
        watch = new(roots, verify);
        watchedRevision = files.MediaRevision;
    }

    private void PollPackages(long now)
    {
        if (disposed) return;
        try
        {
            LocalizationRoots.Digest current;
            if (synchronousPoll)
            {
                if (now < nextPoll) return;
                nextPoll = now + 1000;
                languages = session.Sources.Languages;
                current = LocalizationRoots.Capture(files).Signature();
            }
            else
            {
                // Drag/drop and console commands can change the pack list outside this overlay.
                if (watchedRevision != files.MediaRevision) Watch(LocalizationRoots.Capture(files), verify: true);
                if (watch?.Poll(languages) is not { } scan) return;
                if (scan.Error is not null) { Warn("l10n: " + scan.Error); return; }
                if (ReferenceEquals(languages, scan.Previous)) languages = scan.Languages;
                current = scan.Signature;
            }
            if (current == LocalizationRoots.Digest.Missing)
            {
                // Moving a watched root can leave a live handle on its old directory without
                // raising Error. Drop it and use the unavailable-directory fallback until return.
                if (!synchronousPoll && signature != current) Watch(LocalizationRoots.Capture(files), verify: false);
                signature = current;
            }
            else if (current != signature) Perform("reload", null, current);
        }
        catch (Exception ex) when (TranslationSources.IsSourceError(ex)) { Warn("l10n: " + ex.Message); }
    }

    public PresentationList Compose(PresentationList scene, ScenePresenter presenter)
    {
        if (!Visible && !DebugLayout && !ChoosingFont && !ChoosingPath && toast is null) return scene;
        var items = scene.Items.ToList();
        bool drawingPanel = false;
        if (DebugLayout)
        {
            foreach (var obj in vm.Scene.DrawOrder().Where(o => o.Get(PropertyType.PR_VISIBLE).AsBool()))
            {
                var hit = presenter.Hits.FirstOrDefault(h => h.Owner == obj);
                var (x, y) = vm.Scene.Position(obj);
                var bounds = hit?.Bounds ?? new RectF(x, y, obj.Get(PropertyType.PR_WIDTH).AsInt(), obj.Get(PropertyType.PR_HEIGHT).AsInt());
                if (bounds.Width <= 0 || bounds.Height <= 0) continue;
                var layout = obj.TextPlayback is null ? null : text.Layout(obj);
                bool overflow = layout is not null && (layout.Size.Y > bounds.Height || layout.Lines.Any(l => l.Width > bounds.Width));
                var color = overflow ? new TextColor(255, 80, 80) : obj.TextPlayback is null ? new TextColor(70, 220, 255) : new TextColor(120, 255, 120);
                Outline(bounds, color); Label(obj.Name + (overflow ? " [overflow]" : ""), new(bounds.X + 2, Math.Max(0, bounds.Y - 15)), 12, color);
            }
        }
        if (Visible && !ChoosingFont && !ChoosingPath)
        {
            drawingPanel = true;
            var ui = PickerLocale; TextColor blue = new(170, 205, 240);
            items.Add(new SolidItem(new(16, 16, PanelWidth, 370), new(18, 24, 38, 245)));
            bool closeHover = mouseInside && mouse.X >= 16 + PanelWidth - 36 && mouse.X < 16 + PanelWidth - 8 && mouse.Y >= 20 && mouse.Y < 48;
            if (closeHover) items.Add(new SolidItem(new(16 + PanelWidth - 36, 20, 28, 28), new(44, 66, 95)));
            Label(ui[UiText.PathPanel], new(30, 28), 22, TextColor.White);
            string font = text.FontOverride ?? ui[UiText.DefaultFont];
            if (text.FontScale != 100) font += ui.Chinese ? $"（{text.FontScale}%）" : $" ({text.FontScale}%)";
            string summary = ui.Format(UiText.PathHint, Warnings.Count) + (files.AssetPacks.Count > 0 ? ui.Format(UiText.PathAssetPackCount, files.AssetPacks.Count) : "");
            string[] rows = [ui.Format(UiText.PathLanguage, session.Package?.Manifest.DisplayName ?? ui[UiText.COriginal]),
                ui.Format(UiText.PathFont, font), ui[UiText.PathReload], ui.Format(UiText.PathLayout, ui.State(DebugLayout)),
                ui[UiText.PathAddRow], ui[UiText.PathRemoveRow]];
            for (int i = 0; i < rows.Length; i++)
            {
                if (i == row) items.Add(new SolidItem(new(23, 65 + i * 40, PanelWidth - 14, 36), new(44, 66, 95)));
                if (i < 4) Label($"F{i + 7}", new(30, 71 + i * 40), 18, blue);
                Label(rows[i], new(78, 71 + i * 40), 18, RowEnabled(i) ? TextColor.White : new(120, 130, 150));
            }
            var lang = languages.FirstOrDefault(l => StringComparer.OrdinalIgnoreCase.Equals(l.Language, Language));
            Label(SourceLabel(lang), new(30, 314), 14, lang?.Missing == true ? new(255, 133, 128) : blue);
            Label("×", new(16 + PanelWidth - 31, 20), 24, TextColor.White);
            Label(summary, new(30, 344), 14, TextColor.White);
        }
        if (picker is not null) items.AddRange(picker.Items(fonts, text.OutputScale, PickerLocale));
        float toastTop = 12;
        if (dialogModel is not null || ChoosingPath)
        {
            var bar = DialogBanner(ChoosingPath ? UiText.PathBanner : UiText.FontBanner); items.AddRange(bar);
            toastTop += ((SpriteItem)bar[0]).Destination.Height + 8;
        }
        ComposeToasts(items, toastTop);
        return scene with { Items = items };

        void Label(string value, Vector2 position, int size, TextColor color)
        {
            var layout = new TextLayout(fonts).Layout([new TextRun(value, new() { FontFamily = drawingPanel ? "Microsoft YaHei UI" : "Microsoft YaHei", Size = size, Color = color, OutlineWidth = 1 })],
                new(Math.Max(1, vm.Width - position.X - 20), OutputScale: text.OutputScale) { Wrap = false });
            items.Add(new TextItem(layout, position) { Clip = drawingPanel ? new(23, 16, PanelWidth - 14, 370) : null });
        }
        void Outline(RectF b, TextColor c)
        {
            items.Add(new SolidItem(new(b.X, b.Y, b.Width, 1), c)); items.Add(new SolidItem(new(b.X, b.Y + b.Height - 1, b.Width, 1), c));
            items.Add(new SolidItem(new(b.X, b.Y, 1, b.Height), c)); items.Add(new SolidItem(new(b.X + b.Width - 1, b.Y, 1, b.Height), c));
        }
    }
}
