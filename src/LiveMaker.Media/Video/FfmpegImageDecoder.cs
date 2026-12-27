using LiveMaker.Core.Imaging;

namespace LiveMaker.Media.Video;

/// <summary>Decodes image containers through the bundled LGPL FFmpeg decoder, including animated images.</summary>
public static class FfmpegImageDecoder
{
    public static bool TryDecode(FfmpegBackend backend, ReadOnlyMemory<byte> data, out RgbaImage[] frames, out int[] delaysMs)
    {
        frames = []; delaysMs = [];
        if (!backend.Available || backend.Prepare(data, allowUnknownDuration: true) is not { Info.HasVideo: true } asset) return false;
        try
        {
            using var picture = new FfmpegPicture(asset);
            var decoded = new List<RgbaImage>();
            var times = new List<double>();
            while (double.IsFinite(picture.NextMs))
            {
                double time = picture.ReadThrough(picture.NextMs, CancellationToken.None);
                if (time < 0) continue;
                var image = new RgbaImage(asset.Info.Width, asset.Info.Height, new byte[checked(asset.Info.Width * asset.Info.Height * 4)]);
                picture.CopyPixels(image.Pixels);
                decoded.Add(image); times.Add(time);
            }
            if (decoded.Count == 0) return false;
            frames = decoded.ToArray(); delaysMs = new int[decoded.Count];
            for (int i = 0; i < delaysMs.Length; i++)
            {
                double next = i + 1 < times.Count ? times[i + 1] : asset.Info.DurationMs;
                double delay = next - times[i];
                delaysMs[i] = (int)Math.Clamp(Math.Round(delay), 1, 60_000);
                if (!double.IsFinite(delay) || delay <= 0) delaysMs[i] = 100;
            }
            return true;
        }
        catch (InvalidDataException) { frames = []; delaysMs = []; return false; }
    }
}
