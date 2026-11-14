namespace LiveMaker.Player;

public static class WindowSizing
{
    public static IReadOnlyList<double> Scales { get; } = Array.AsReadOnly(new[] { .5, .75, 1, 1.5, 2 });
    public static (int Width, int Height) Size(int width, int height, double scale, double dpi = 1) =>
        (Math.Max(1, checked((int)Math.Round(width * scale * dpi))), Math.Max(1, checked((int)Math.Round(height * scale * dpi))));
}
