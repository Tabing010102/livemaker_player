using System.Numerics;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Overlay;

public sealed partial class LocalizationOverlay
{
    // Version 1 replays have four local operations and no path dialogs or per-user settings.
    // Preserve their capture format, including game-language labels independent of the user's Windows UI.
    private void ComposeScenarioPanel(List<PresentationItem> items, Action<string, Vector2, int, TextColor> label)
    {
        var ui = new ConsoleLocale(Language?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true);
        items.Add(new SolidItem(new(16, 16, PanelWidth, 294), new(18, 24, 38, 245)));
        label(ui[UiText.PathPanel], new(30, 28), 22, TextColor.White);
        string[] rows = [
            $"F7  {ui.Select("Language", "语言")}: {session.Package?.Manifest.DisplayName ?? "Original / 原文"}",
            $"F8  {ui[UiText.Font]}: {text.FontOverride ?? ui.Select("Script default", "脚本默认")}",
            $"F9  {ui[UiText.PathReload]}", $"F10 {ui.Select("Layout bounds", "布局边界")}: {(DebugLayout ? "ON" : "OFF")}" ];
        for (int i = 0; i < rows.Length; i++)
        {
            if (i == row) items.Add(new SolidItem(new(23, 65 + i * 40, PanelWidth - 14, 36), new(44, 66, 95)));
            label(rows[i], new(30, 71 + i * 40), 18, TextColor.White);
        }
        label(status, new(30, 238), 14, new(170, 205, 240));
        label(ui.Select($"Up/Down select, Left/Right change; {Warnings.Count} diagnostics", $"↑↓ 选择，←→ 切换；诊断 {Warnings.Count} 条"), new(30, 274), 14, TextColor.White);
    }
}
