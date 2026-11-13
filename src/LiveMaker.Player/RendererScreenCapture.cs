using LiveMaker.Core.Host;
using LiveMaker.Core.Imaging;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player;

public sealed class RendererScreenCapture : IScreenCapture
{
    public PresentationRenderer? Renderer { get; set; }
    public ScenePresenter? Presenter { get; set; }
    public RgbaImage? Capture(int width, int height, bool backSurface)
    {
        if (Renderer is null || Presenter is null) return null;
        var image = Renderer.CaptureScene(Presenter.Build(backSurface, updateHits: false));
        width = width > 0 ? width : Renderer.LogicalWidth; height = height > 0 ? height : Renderer.LogicalHeight;
        var pixels = new byte[checked(width * height * 4)];
        var viewport = Renderer.Viewport;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int sx = Math.Clamp((int)(viewport.X + (x + .5f) * viewport.Width / width), 0, image.Width - 1);
                int sy = Math.Clamp((int)(viewport.Y + (y + .5f) * viewport.Height / height), 0, image.Height - 1);
                image.Pixels.AsSpan((sy * image.Width + sx) * 4, 4).CopyTo(pixels.AsSpan((y * width + x) * 4, 4));
            }
        return new(width, height, pixels);
    }
}
