using System.Collections.Concurrent;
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
    private (bool Chinese, float Scale) bannerKey;
    private PresentationItem[]? banner;

    internal bool OpenFontPicker()
    {
        if (dialogModel is not null) { nativeDialog!.Raise(); return true; }
        if (dialogFactory is not null)
        {
            try
            {
                nativeDialog ??= dialogFactory(dialogEvents);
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
            SelectedFont, message?.TextPlayback?.VisibleText, string.IsNullOrEmpty(scriptFont) ? "MS Gothic" : scriptFont);

        bool VisibleInScene(SceneObject? item)
        {
            for (; item is not null; item = vm.Scene.Find(item.Parent))
                if (!item.Get(PropertyType.PR_VISIBLE).AsBool() || item.Kind == SceneObjectKind.Cabinet) return false;
            return true;
        }
    }

    private void DrainDialogEvents()
    {
        while (dialogEvents.TryDequeue(out var e))
        {
            // A language switch, command, or second opening may have overtaken a pending UI timer.
            if (dialogModel?.Session != e.Session) continue;
            switch (e.Action)
            {
                case FontDialogAction.Preview: SetDisplayFont(e.Value); break;
                case FontDialogAction.RevertPreview: SetDisplayFont(SelectedFont); break;
                case FontDialogAction.Commit: Perform("font", e.Value); break;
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
        dialogModel = null; nativeDialog!.Hide(); banner = null;
    }
    internal void CloseFontPicker()
    {
        if (dialogModel is not null) SetDisplayFont(SelectedFont);
        DismissFontPicker();
    }
    public void Dispose() => nativeDialog?.Dispose();

    private PresentationItem[] DialogBanner()
    {
        var key = (PickerLocale.Chinese, text.OutputScale);
        if (banner is not null && key == bannerKey) return banner;
        var layout = new TextLayout(fonts).Layout([new TextRun(PickerLocale[UiText.FontBanner],
            new() { FontFamily = "Microsoft YaHei UI", Size = 16, Color = TextColor.White })], new(vm.Width, OutputScale: text.OutputScale) { Wrap = false });
        int w = (int)Math.Ceiling(layout.Lines[0].Width) + 24, h = (int)Math.Ceiling(layout.Size.Y) + 12;
        var pixels = new byte[w * h * 4]; const int radius = 6;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float dx = Math.Max(0, radius - Math.Min(x + .5f, w - x - .5f)), dy = Math.Max(0, radius - Math.Min(y + .5f, h - y - .5f));
            int i = 4 * (y * w + x); pixels[i] = 18; pixels[i + 1] = 24; pixels[i + 2] = 38;
            pixels[i + 3] = (byte)(220 * Math.Clamp(radius + .5f - MathF.Sqrt(dx * dx + dy * dy), 0, 1));
        }
        float left = (vm.Width - w) / 2f;
        bannerKey = key;
        return banner = [new SpriteItem(new(w, h, pixels), new(left, 12, w, h)), new TextItem(layout, new(left + 12, 18))];
    }
}
