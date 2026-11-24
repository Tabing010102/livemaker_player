using System.Globalization;
using System.Runtime.InteropServices;

namespace LiveMaker.Media.Video;

/// <summary>Offline evidence from the actual decoder in a published Player. No device, render clock or dropped frames.</summary>
public static class MediaDecodeProbe
{
    public static void Write(string input, string output)
    {
        var backend = new FfmpegBackend();
        var asset = backend.Prepare(File.ReadAllBytes(input)) ?? throw new InvalidDataException(backend.LastError);
        Directory.CreateDirectory(output);
        FileStream Create(string name) => new(Path.Combine(output, name), FileMode.CreateNew, FileAccess.Write);
        if (asset.Info.HasAudio)
        {
            using var raw = Create("stereo.f32le");
            using var pcm = new FfmpegPcm(asset, asset.OutputFrames);
            var block = new float[8192]; int n;
            while ((n = pcm.Read(block, 0, block.Length)) != 0) raw.Write(MemoryMarshal.AsBytes(block.AsSpan(0, n)));
        }
        if (asset.Info.HasVideo)
        {
            using var raw = Create("video.rgba");
            using var times = new StreamWriter(Create("video-ms.txt"));
            using var picture = new FfmpegPicture(asset);
            while (double.IsFinite(picture.NextMs))
            {
                var (ms, image) = picture.ReadThrough(picture.NextMs, CancellationToken.None);
                if (image is null) continue;
                raw.Write(image.Pixels); times.WriteLine(ms.ToString("R", CultureInfo.InvariantCulture));
            }
        }
    }
}
