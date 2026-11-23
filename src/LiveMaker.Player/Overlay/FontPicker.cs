using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;
using Raylib_cs;

namespace LiveMaker.Player.Overlay;

/// <summary>Modal only for game input. Layout and hit tests share game coordinates, including under letterboxing.</summary>
internal sealed class FontPicker
{
    private readonly string?[] choices;
    private readonly string? packageDefault;
    private readonly int current, rows;
    private readonly float x, y, width, unit;
    private int selected, first;
    private IReadOnlyList<PresentationItem>? cached;
    private (int Selected, int First, float Scale, bool Chinese) cacheKey;

    public FontPicker(string?[] choices, string? currentFont, string? packageDefault, int gameWidth, int gameHeight)
    {
        this.choices = choices; this.packageDefault = packageDefault;
        current = Array.FindIndex(choices, f => string.Equals(f, currentFont, StringComparison.OrdinalIgnoreCase));
        unit = Math.Min(1, Math.Min(gameWidth / 360f, gameHeight / 180f));
        width = Math.Min(580 * unit, gameWidth - 16 * unit);
        rows = Math.Clamp((int)((gameHeight / unit - 112) / 28), 1, Math.Min(12, choices.Length));
        x = (gameWidth - width) / 2; y = (gameHeight - (88 + 28 * rows) * unit) / 2;
        Move(Math.Max(0, current));
    }

    private void Move(int index)
    {
        selected = Math.Clamp(index, 0, choices.Length - 1);
        first = Math.Clamp(first, Math.Max(0, selected - rows + 1), Math.Min(selected, choices.Length - rows));
    }

    public void Input(PlayerInput input, Action<string?> apply, Action cancel)
    {
        foreach (var key in input.PressedKeys)
        {
            switch ((KeyboardKey)key)
            {
                case KeyboardKey.Escape or KeyboardKey.F8: cancel(); return;
                case KeyboardKey.Enter or KeyboardKey.KpEnter: apply(choices[selected]); return;
                case KeyboardKey.Up: Move(selected - 1); break;
                case KeyboardKey.Down: Move(selected + 1); break;
                case KeyboardKey.PageUp: Move(selected - rows); break;
                case KeyboardKey.PageDown: Move(selected + rows); break;
                case KeyboardKey.Home: Move(0); break;
                case KeyboardKey.End: Move(choices.Length - 1); break;
            }
        }
        if (!input.MouseInside) return;
        if (input.Wheel != 0)
        {
            int scroll = -Math.Sign(input.Wheel) * 3;
            first = Math.Clamp(first + scroll, 0, choices.Length - rows);
            Move(Math.Clamp(selected + scroll, first, first + rows - 1));
        }
        if (!input.LeftPressed) return;
        float dx = (input.Mouse.X - x) / unit, dy = (input.Mouse.Y - y) / unit;
        if (dx < 0 || dx >= width / unit || dy < 0 || dy >= 88 + 28 * rows || dy < 40 && dx >= width / unit - 100) { cancel(); return; }
        if (dy >= 40 && dy < 40 + rows * 28) apply(choices[first + (int)((dy - 40) / 28)]);
    }

    public IReadOnlyList<PresentationItem> Items(FontProvider fonts, float scale, ConsoleLocale ui)
    {
        var key = (selected, first, scale, ui.Chinese);
        if (cached is not null && cacheKey == key) return cached;
        var items = new List<PresentationItem>();
        Box(0, 0, width / unit, 88 + rows * 28, new(18, 24, 38));
        Label(ui[UiText.ChooseFont], 12, 6, 21);
        Label(ui[UiText.CancelFont], width / unit - 98, 8, 15);
        for (int row = 0; row < rows; row++)
        {
            int i = first + row, top = 40 + row * 28;
            if (i == selected) Box(4, top, width / unit - 8, 28, new(44, 76, 110));
            string name = choices[i] ?? (ui[UiText.PickerDefault] + " · " + (packageDefault ?? ui[UiText.DefaultFont]));
            Label((i == current ? "✓  " : "    ") + name, 10, top + 2, 17);
        }
        Label($"{selected + 1}/{choices.Length}   " + ui[UiText.FontHint], 10, 50 + rows * 28, 14);
        cacheKey = key; return cached = items;

        void Box(float left, float top, float w, float h, TextColor color) => items.Add(new SolidItem(new(x + left * unit, y + top * unit, w * unit, h * unit), color));
        void Label(string value, float left, float top, int size)
        {
            var layout = new TextLayout(fonts).Layout([new TextRun(value, new() { FontFamily = "Microsoft YaHei", Size = Math.Max(1, (int)(size * unit)), Color = TextColor.White })],
                new(Math.Max(1, width - left * unit), OutputScale: scale) { Wrap = false });
            items.Add(new TextItem(layout, new(x + left * unit, y + top * unit)) { Clip = new(x, y, width, (88 + rows * 28) * unit) });
        }
    }
}
