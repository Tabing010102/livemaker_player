using System.Collections.Concurrent;
using System.Globalization;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Overlay;

public sealed partial class LocalizationOverlay
{
    private readonly PlayerFontSettings? settings;
    private readonly Func<ConcurrentQueue<FontDialogEvent>, IFontDialog>? dialogFactory;
    private readonly ConcurrentQueue<FontDialogEvent> dialogEvents = new();
    private IFontDialog? nativeDialog;
    private FontDialogModel? dialogModel;
    private int dialogSession;
    private (UiText Message, bool Chinese, float Scale) bannerKey;
    private PresentationItem[]? banner;

    internal string FontScaleCommand(CommandSpec command, string? arg, ConsoleLocale ui)
    {
        if (arg is not null)
        {
            int n;
            if (arg.Equals("reset", StringComparison.OrdinalIgnoreCase)) n = 100;
            else if (arg.Length > 1 && arg[0] is '+' or '-' && int.TryParse(arg.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int delta))
                n = (int)Math.Clamp((long)SelectedScale + (arg[0] == '+' ? delta : -delta), 50, 200);
            else if (!int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n is < 50 or > 200) throw command.Invalid(ui);
            CommitScale(n);
        }
        var tag = (Language ?? "").ToLowerInvariant().Split('-');
        string label = tag[0] switch { "" => ui[UiText.SizeOriginal], "zh" => ui[tag.Any(t => t is "hant" or "hk" or "tw" or "mo") ? UiText.SizeHant : UiText.SizeHans],
            _ => session.Package?.Manifest.DisplayName ?? Language! };
        return ui.Format(UiText.SizeStatus, FontScale, label);
    }

    internal bool OpenFontPicker()
    {
        if (Dialogs.RaiseIfBusy()) return true;
        if (dialogFactory is not null)
        {
            try
            {
                nativeDialog ??= dialogFactory(dialogEvents);
                if (!Dialogs.Enter(nativeDialog.Raise)) return true;
                dialogModel = Snapshot(++dialogSession);
                nativeDialog.Show(dialogModel);
                return true;
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or System.Runtime.InteropServices.ExternalException)
            { DialogFailed(e.Message); }
        }
        else OpenFallback();
        return false;
    }

    private FontDialogModel Snapshot(int sessionId)
    {
        var message = vm.Scene.DrawOrder().Where(o => o.Kind == SceneObjectKind.Message && o.TextPlayback is { Finished: false } p &&
                !string.IsNullOrWhiteSpace(p.VisibleText) && VisibleInScene(o))
            .OrderBy(o => o.TextPlayback!.NextGlyphAt).LastOrDefault();
        string? scriptFont = message?.Get(PropertyType.PR_FONTNAME).AsString();
        return FontDialogModel.Build(sessionId, PickerLocale.Chinese, session.Language, catalog.Faces, session.Package?.Manifest.Fonts ?? [],
            SelectedFont, message?.TextPlayback?.VisibleText, string.IsNullOrEmpty(scriptFont) ? "MS Gothic" : scriptFont) with { Scale = SelectedScale };

        bool VisibleInScene(SceneObject? item)
        {
            for (; item is not null; item = vm.Scene.Find(item.Parent))
                if (!item.Get(PropertyType.PR_VISIBLE).AsBool() || item.Kind == SceneObjectKind.Cabinet) return false;
            return true;
        }
    }

    private void DrainDialogEvents()
    {
        nativeDialog?.Poll();
        while (dialogEvents.TryDequeue(out var e))
        {
            // A language switch, command, or second opening may have overtaken a pending UI timer.
            if (dialogModel?.Session != e.Session) continue;
            switch (e.Action)
            {
                case FontDialogAction.Preview: SetDisplayFont(e.Value, e.Scale); break;
                case FontDialogAction.RevertPreview: SetDisplayFont(SelectedFont, SelectedScale); break;
                case FontDialogAction.Commit: CommitFont(e.Value, e.Scale); break;
                case FontDialogAction.Cancel: CloseFontPicker(); break;
                case FontDialogAction.NextLanguage: Perform("language", NextLanguage(1)); break;
                case FontDialogAction.Reload: Perform("reload"); break;
                case FontDialogAction.Failed: DialogFailed(e.Value!); break;
            }
        }
        if (dialogModel is not null && dialogModel.Chinese != PickerLocale.Chinese)
            nativeDialog!.Relabel(dialogModel = Snapshot(dialogModel.Session));
    }

    private void DialogFailed(string reason)
    {
        Warn("Font dialog: " + reason);
        CloseFontPicker(); nativeDialog?.Dispose(); nativeDialog = null; OpenFallback();
    }
    private void OpenFallback() => picker = new(FontChoices(), SelectedFont, session.Package?.Manifest.Fonts.FirstOrDefault(), vm.Width, vm.Height);
    private void DismissFontPicker()
    {
        picker = null;
        if (dialogModel is null) return;
        dialogModel = null; nativeDialog!.Hide(); Dialogs.Leave(nativeDialog.Raise); banner = null;
    }
    internal void CloseFontPicker()
    {
        if (dialogModel is not null) SetDisplayFont(SelectedFont, SelectedScale);
        DismissFontPicker();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        watch?.Dispose(); watch = null;
        CloseFontPicker(); nativeDialog?.Dispose();
    }

    private PresentationItem[] DialogBanner(UiText message)
    {
        var key = (message, PickerLocale.Chinese, text.OutputScale);
        if (banner is not null && key == bannerKey) return banner;
        bannerKey = key; return banner = MakeBanner(PickerLocale[message], 12, TextColor.White, wrap: false);
    }
    private PresentationItem[] MakeBanner(string value, float top, TextColor color, bool wrap)
    {
        int limit = Math.Max(1, (int)(vm.Width * .8f) - 24);
        TextLayoutResult Layout(string s) => new TextLayout(fonts).Layout([new TextRun(s,
            new() { FontFamily = "Microsoft YaHei UI", Size = 16, Color = color })], new(limit, OutputScale: text.OutputScale) { Wrap = wrap });
        var layout = Layout(value);
        if (wrap && layout.Lines.Count > 2)
        {
            int lo = 0, hi = value.Length;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (Layout(value[..mid] + "…").Lines.Count <= 2) lo = mid; else hi = mid - 1; }
            layout = Layout(value[..lo].TrimEnd() + "…");
        }
        int w = (int)Math.Ceiling(layout.Lines.Max(l => l.Width)) + 24, h = (int)Math.Ceiling(layout.Size.Y) + 12;
        var pixels = new byte[w * h * 4]; const int radius = 6;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float dx = Math.Max(0, radius - Math.Min(x + .5f, w - x - .5f)), dy = Math.Max(0, radius - Math.Min(y + .5f, h - y - .5f));
            int i = 4 * (y * w + x); pixels[i] = 18; pixels[i + 1] = 24; pixels[i + 2] = 38;
            pixels[i + 3] = (byte)(220 * Math.Clamp(radius + .5f - MathF.Sqrt(dx * dx + dy * dy), 0, 1));
        }
        float left = (vm.Width - w) / 2f;
        return [new SpriteItem(new(w, h, pixels), new(left, top, w, h)), new TextItem(layout, new(left + 12, top + 6))];
    }
}
