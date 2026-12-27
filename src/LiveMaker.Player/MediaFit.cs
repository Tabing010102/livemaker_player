using LiveMaker.Core.Archive;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player;

public readonly record struct MediaFitResult(RectF Destination, RectF Source);

public static class MediaFit
{
    public static MediaFitResult Compute(RectF bounds, int imageWidth, int imageHeight, MediaFitMode mode)
    {
        if (imageWidth <= 0 || imageHeight <= 0) throw new ArgumentOutOfRangeException(nameof(imageWidth));
        var full = new RectF(0, 0, imageWidth, imageHeight);
        if (mode == MediaFitMode.Native) return new(new(bounds.X, bounds.Y, imageWidth, imageHeight), full);
        if (bounds.Width <= 0 || bounds.Height <= 0) return new(bounds, full);
        float scale = mode == MediaFitMode.Cover
            ? Math.Max(bounds.Width / imageWidth, bounds.Height / imageHeight)
            : Math.Min(bounds.Width / imageWidth, bounds.Height / imageHeight);
        float width = imageWidth * scale, height = imageHeight * scale;
        if (mode == MediaFitMode.Cover)
        {
            float sourceWidth = bounds.Width / scale, sourceHeight = bounds.Height / scale;
            return new(bounds, new((imageWidth - sourceWidth) / 2, (imageHeight - sourceHeight) / 2, sourceWidth, sourceHeight));
        }
        return new(new(bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2, width, height), full);
    }
}
