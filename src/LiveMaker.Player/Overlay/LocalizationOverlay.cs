using System.Numerics;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Input;
using Raylib_cs;

namespace LiveMaker.Player.Overlay;

public sealed record LocalizationAction(long TimeMs, string Action, string? Value = null);

/// <summary>Independent player UI; consumes its own keys before SceneInput sees them.</summary>
public sealed class LocalizationOverlay
{
    private readonly TranslationSession session;
    private readonly GameFileSystem files;
    private readonly LmVm vm;
    private readonly FontProvider fonts;
    private readonly VmTextMeasurer text;
    private readonly string[] fontNames;
    private readonly Dictionary<string, string?> selectedFonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<LocalizationAction> actions;
    private readonly Action<string> diagnostic;
    private IReadOnlyList<AvailableLanguage> languages;
    private string signature = "";
    private long nextPoll;
    private int row;
    private string status = "F6: localization / 本地化";
    private readonly HashSet<int> swallowedKeys = [];
    private bool blockedFrame;
    public bool Visible { get; private set; }
    public bool BlocksGameInput => Visible || blockedFrame;
    public bool DebugLayout { get; private set; }
    public static PlayerInput EmptyInput { get; } = new(Vector2.Zero, false, false, false, false, 0, [], [], [], "", "", 0);
    public List<string> Changes { get; } = [];
    public List<string> Warnings { get; } = [];

    public LocalizationOverlay(TranslationSession session, GameFileSystem files, LmVm vm, FontProvider fonts, VmTextMeasurer text,
        SystemFontCatalog catalog, string? initialFont = null, IEnumerable<LocalizationAction>? actions = null, Action<string>? diagnostic = null)
    {
        this.session = session; this.files = files; this.vm = vm; this.fonts = fonts; this.text = text;
        this.diagnostic = diagnostic ?? Console.Error.WriteLine;
        languages = session.Discover();
        fontNames = new[] { "Microsoft YaHei", "SimHei", "SimSun", "MS Gothic", "Noto Sans CJK SC" }
            .Concat(catalog.Faces.Select(f => f.Face.Names.First())).Where(n => catalog.Find(n) is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        this.actions = new((actions ?? []).OrderBy(a => a.TimeMs));
        selectedFonts[session.Language ?? ""] = initialFont;
        ApplyFont(); signature = Signature(); CollectWarnings();
    }

    public PlayerInput Update(PlayerInput input, long now)
    {
        bool wasVisible = Visible;
        while (actions.TryPeek(out var action) && now >= action.TimeMs) { actions.Dequeue(); Perform(action.Action, action.Value); }
        foreach (var key in input.PressedKeys)
        {
            switch ((KeyboardKey)key)
            {
                case KeyboardKey.F6: Visible = !Visible; break;
                case KeyboardKey.F7: CycleLanguage(1); break;
                case KeyboardKey.F8: CycleFont(1); break;
                case KeyboardKey.F9: Perform("reload"); break;
                case KeyboardKey.F10: Perform("layout"); break;
                case KeyboardKey.Escape when Visible: Visible = false; break;
                case KeyboardKey.Up when Visible: row = (row + 3) % 4; break;
                case KeyboardKey.Down when Visible: row = (row + 1) % 4; break;
                case KeyboardKey.Left when Visible: ActivateRow(-1); break;
                case KeyboardKey.Right or KeyboardKey.Enter when Visible: ActivateRow(1); break;
            }
        }
        if (Visible && input.LeftPressed && input.Mouse.X is >= 16 and <= 640 && input.Mouse.Y is >= 65 and < 225)
        { row = Math.Clamp((int)((input.Mouse.Y - 65) / 40), 0, 3); ActivateRow(1); }
        if (now >= nextPoll)
        {
            nextPoll = now + 1000;
            try { var current = Signature(); if (current != signature) Perform("reload"); }
            catch (IOException ex) { status = ex.Message; }
        }
        bool blocked = blockedFrame = Visible || wasVisible;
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

    public void Perform(string action, string? value = null)
    {
        try
        {
            switch (action)
            {
                case "language": session.Select(string.IsNullOrEmpty(value) || value == "original" ? null : value, vm); ApplyFont(); break;
                case "reload": session.Reload(vm); languages = session.Discover(); ApplyFont(); break;
                case "font":
                    if (value is not null && !fontNames.Contains(value, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("Font was not found: " + value);
                    selectedFonts[session.Language ?? ""] = value; ApplyFont(); break;
                case "layout": DebugLayout = value is null ? !DebugLayout : value == "on"; break;
                case "menu": Visible = value is null ? !Visible : value == "on"; break;
                default: throw new ArgumentException("Unknown localization action: " + action);
            }
            signature = Signature(); CollectWarnings();
            status = $"{session.Package?.Manifest.DisplayName ?? "Original / 原文"} · {text.FontOverride ?? "script font"}";
            Changes.Add($"{vm.Now}ms {action}={value ?? ""}; {status}");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or ArgumentException or InvalidOperationException)
        { status = ex.Message; Warn("l10n: " + ex.Message); }
    }
    private void ApplyFont()
    {
        fonts.SetFallbacks(session.Package?.Manifest.Fonts ?? []);
        fonts.LoadPixelFonts(files, vm.Expressions.Encoding.GameEncoding, Warn);
        text.FontOverride = selectedFonts.GetValueOrDefault(session.Language ?? "") ?? session.Package?.Manifest.Fonts.FirstOrDefault();
        vm.ReflowLocalizedText();
    }
    private void CollectWarnings()
    {
        foreach (var entry in session.Report.Diagnostics) Warn(entry.ToString());
    }
    private void Warn(string message) { if (!Warnings.Contains(message, StringComparer.Ordinal)) { Warnings.Add(message); diagnostic(message); } }
    private void CycleLanguage(int direction)
    {
        var choices = new string?[] { null }.Concat(languages.Select(l => l.Language)).ToArray();
        int current = Array.IndexOf(choices, session.Language);
        Perform("language", choices[(Math.Max(0, current) + direction + choices.Length) % choices.Length]);
    }
    private void CycleFont(int direction)
    {
        var choices = new string?[] { null }.Concat((session.Package?.Manifest.Fonts ?? []).Where(n => fontNames.Contains(n, StringComparer.OrdinalIgnoreCase)))
            .Concat(fontNames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        int current = Array.IndexOf(choices, selectedFonts.GetValueOrDefault(session.Language ?? ""));
        Perform("font", choices[(Math.Max(0, current) + direction + choices.Length) % choices.Length]);
    }
    private void ActivateRow(int direction)
    {
        switch (row) { case 0: CycleLanguage(direction); break; case 1: CycleFont(direction); break; case 2: Perform("reload"); break; case 3: Perform("layout"); break; }
    }
    private string Signature()
    {
        if (session.Language is null) return "";
        var directory = files.LanguageDirectory(session.Language);
        if (!Directory.Exists(directory)) return "missing";
        return string.Join('|', Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(p => !Path.GetFileName(p).EndsWith("-report.json", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)
            .Select(p => { var info = new FileInfo(p); return FormattableString.Invariant($"{p}:{info.Length}:{info.LastWriteTimeUtc.Ticks}"); }));
    }

    public PresentationList Compose(PresentationList scene, ScenePresenter presenter)
    {
        if (!Visible && !DebugLayout) return scene;
        var items = scene.Items.ToList();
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
        if (Visible)
        {
            bool zh = session.Language?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true;
            float panelWidth = Math.Min(vm.Width - 32, 640);
            items.Add(new SolidItem(new(16, 16, panelWidth, 294), new(18, 24, 38, 245)));
            Label(zh ? "本地化设置  ·  F6 关闭" : "Localization  ·  F6 close", new(30, 28), 22, TextColor.White);
            string[] rows = [
                $"F7  {(zh ? "语言" : "Language")}: {session.Package?.Manifest.DisplayName ?? "Original / 原文"}",
                $"F8  {(zh ? "字体" : "Font")}: {text.FontOverride ?? (zh ? "脚本默认" : "Script default")}",
                zh ? "F9  重新加载译文（文件变化时自动重载）" : "F9  Reload translations (also watches file changes)",
                $"F10 {(zh ? "布局边界" : "Layout bounds")}: {(DebugLayout ? "ON" : "OFF")}" ];
            for (int i = 0; i < rows.Length; i++)
            {
                if (i == row) items.Add(new SolidItem(new(23, 65 + i * 40, panelWidth - 14, 36), new(44, 66, 95)));
                Label(rows[i], new(30, 71 + i * 40), 18, TextColor.White);
            }
            Label(status, new(30, 238), 14, new(170, 205, 240));
            Label(zh ? $"↑↓ 选择，←→ 切换；诊断 {Warnings.Count} 条" : $"Up/Down select, Left/Right change; {Warnings.Count} diagnostics", new(30, 274), 14, TextColor.White);
        }
        return scene with { Items = items };

        void Label(string value, Vector2 position, int size, TextColor color)
        {
            var layout = new TextLayout(fonts).Layout([new TextRun(value, new() { FontFamily = "Microsoft YaHei", Size = size, Color = color, OutlineWidth = 1 })],
                new(Math.Max(1, vm.Width - position.X - 20), OutputScale: text.OutputScale) { Wrap = false });
            items.Add(new TextItem(layout, position));
        }
        void Outline(RectF b, TextColor c)
        {
            items.Add(new SolidItem(new(b.X, b.Y, b.Width, 1), c)); items.Add(new SolidItem(new(b.X, b.Y + b.Height - 1, b.Width, 1), c));
            items.Add(new SolidItem(new(b.X, b.Y, 1, b.Height), c)); items.Add(new SolidItem(new(b.X + b.Width - 1, b.Y, 1, b.Height), c));
        }
    }
}
