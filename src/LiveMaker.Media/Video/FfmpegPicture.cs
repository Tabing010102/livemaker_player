using FFmpeg.AutoGen;
using static LiveMaker.Media.Video.FfmpegInput;

namespace LiveMaker.Media.Video;

/// <summary>Keep a decoded lookahead frame so VFR selection can use actual PTS, even across a long gap.</summary>
internal sealed unsafe class FfmpegPicture : IDisposable
{
    private readonly FfmpegDecoder decoder;
    private readonly int width, height;
    private SwsContext* scale;
    private AVFrame* candidate;
    private AVFrame* rgba;
    public double NextMs => decoder.HasFrame ? decoder.PositionMs : double.PositiveInfinity;
    public long Decoded => decoder.FramesRead;

    public FfmpegPicture(FfmpegAsset asset)
    {
        (width, height) = (asset.Info.Width, asset.Info.Height);
        decoder = new(asset, asset.VideoIndex);
        try
        {
            scale = ffmpeg.sws_alloc_context(); candidate = ffmpeg.av_frame_alloc(); rgba = ffmpeg.av_frame_alloc();
            if (scale == null || candidate == null || rgba == null) throw new OutOfMemoryException();
            rgba->format = (int)AVPixelFormat.AV_PIX_FMT_RGBA; rgba->width = width; rgba->height = height;
            rgba->colorspace = AVColorSpace.AVCOL_SPC_RGB; rgba->color_range = AVColorRange.AVCOL_RANGE_JPEG;
            Check(ffmpeg.av_frame_get_buffer(rgba, 0), "allocate RGBA image");
        }
        catch { Dispose(); throw; }
    }

    public void Seek(double ms)
    {
        ms = Math.Min(ms, decoder.SeekLimitMs);
        decoder.Seek(ms);
        // Some timestamp-based demuxers land on a packet, not an independently decodable frame.
        // If the first complete picture is too late (or EOF), retry an earlier keyframe interval.
        for (double lookback = 500; ms > 0 && (!decoder.HasTimestamp || NextMs > ms); lookback *= 2)
        {
            double earlier = Math.Max(0, ms - lookback);
            decoder.Seek(earlier);
            if (earlier == 0) break;
        }
    }

    /// <summary>Convert the last due picture into the reusable, swscale-aligned RGBA frame; -1 if none.</summary>
    public double ReadThrough(double target, CancellationToken cancel, Func<bool>? superseded = null)
    {
        double ms = -1;
        while (NextMs <= target)
        {
            cancel.ThrowIfCancellationRequested();
            if (superseded?.Invoke() == true) return -1;
            ms = NextMs;
            ffmpeg.av_frame_unref(candidate); ffmpeg.av_frame_move_ref(candidate, decoder.Frame);
            decoder.Advance();
        }
        if (ms < 0) return ms;
        rgba->color_primaries = candidate->color_primaries; rgba->color_trc = candidate->color_trc;
        Check(ffmpeg.sws_scale_frame(scale, rgba, candidate), "convert video to RGBA");
        return ms;
    }

    // No FFmpeg calls. The mailbox grants exclusive read access until the consumer has copied the pixels.
    public void CopyPixels(Span<byte> pixels)
    {
        int stride = width * 4, pitch = rgba->linesize[0];
        if (pitch == stride) new ReadOnlySpan<byte>(rgba->data[0], stride * height).CopyTo(pixels);
        else for (int y = 0; y < height; y++)
            new ReadOnlySpan<byte>(rgba->data[0] + y * pitch, stride).CopyTo(pixels[(y * stride)..]);
    }

    public void Dispose()
    {
        fixed (AVFrame** p = &candidate) ffmpeg.av_frame_free(p);
        fixed (AVFrame** p = &rgba) ffmpeg.av_frame_free(p);
        ffmpeg.sws_freeContext(scale); decoder.Dispose();
    }
}
