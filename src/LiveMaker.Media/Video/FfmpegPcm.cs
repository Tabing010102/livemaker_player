using FFmpeg.AutoGen;
using LiveMaker.Media.Audio;
using static LiveMaker.Media.Video.FfmpegInput;

namespace LiveMaker.Media.Video;

internal sealed unsafe class FfmpegPcm(FfmpegAsset asset, long frameCount) : ISeekablePcmDecoder
{
    private const int Rate = 48_000;
    private readonly FfmpegDecoder decoder = new(asset, asset.AudioIndex);
    private SwrContext* swr;
    private AVChannelLayout layout;
    private int inputRate, inputFormat;
    private float[] converted = [];
    private int begin, end;
    private long position, skip;
    private bool afterSeek, drainComplete;
    public bool CanSeekForLoop => true;

    public void Seek(long frame)
    {
        // Prime transform overlap, the MP3 reservoir and the resampling filter before our target.
        decoder.Seek(Math.Max(0, frame * 1000.0 / Rate - 500));
        ResetResampler();
        begin = end = 0; position = frame; skip = 0; afterSeek = true; drainComplete = false;
    }

    public int Read(float[] samples, int offset, int count)
    {
        int frames = (int)Math.Min(count / 2, frameCount - position);
        var output = samples.AsSpan(offset, frames * 2);
        while (!output.IsEmpty)
        {
            if (begin == end && !Fill()) { output.Clear(); break; } // apad to the declared timeline
            int length = Math.Min(end - begin, output.Length);
            converted.AsSpan(begin, length).CopyTo(output); begin += length; output = output[length..];
        }
        position += frames; return frames * 2;
    }

    private bool Fill()
    {
        double* monoMatrix = stackalloc double[] { 1, 1 };
        while (!drainComplete)
        {
            AVFrame* frame = decoder.HasFrame ? decoder.Frame : null;
            // A concatenated stream can change rate, channel layout or sample representation. Drain the old
            // filter before passing it planes from the new format (which may have fewer channels).
            bool changed;
            fixed (AVChannelLayout* previous = &layout) changed = swr != null && frame != null &&
                (frame->sample_rate != inputRate || frame->format != inputFormat || ffmpeg.av_channel_layout_compare(previous, &frame->ch_layout) != 0);
            if (changed) frame = null;
            if (swr == null)
            {
                if (frame == null) return false;
                if (frame->sample_rate <= 0) throw new InvalidDataException("Invalid audio sample rate.");
                inputRate = frame->sample_rate; inputFormat = frame->format;
                fixed (AVChannelLayout* saved = &layout) Check(ffmpeg.av_channel_layout_copy(saved, &frame->ch_layout), "copy input layout");
                AVChannelLayout stereo;
                ffmpeg.av_channel_layout_default(&stereo, 2);
                fixed (SwrContext** p = &swr) Check(ffmpeg.swr_alloc_set_opts2(p, &stereo, AVSampleFormat.AV_SAMPLE_FMT_FLT, Rate,
                    &frame->ch_layout, (AVSampleFormat)frame->format, frame->sample_rate, 0, null), "allocate resampler");
                if (frame->ch_layout.nb_channels == 1)
                {
                    Check(ffmpeg.swr_set_matrix(swr, monoMatrix, 1), "duplicate mono"); // no -3 dB upmix
                }
                Check(ffmpeg.swr_init(swr), "initialize resampler");
                if (afterSeek)
                {
                    int rate = frame->sample_rate;
                    long first = (long)Math.Round(decoder.PositionMs * rate / 1000);
                    // ASF packet timestamps have only ms precision; its fixed-size transform frames have exact boundaries.
                    if (decoder.TickMs * rate >= 1000 && frame->nb_samples > 0)
                    {
                        long grid = (long)Math.Round((double)first / frame->nb_samples) * frame->nb_samples;
                        if (Math.Abs(grid - first) <= Math.Ceiling(decoder.TickMs * rate / 1000)) first = grid;
                    }
                    int period = rate / (int)ffmpeg.av_gcd(rate, Rate);
                    int phase = (int)((first % period + period) % period);
                    if (phase != 0) Check(ffmpeg.swr_inject_silence(swr, phase), "align resampler phase");
                    skip = Math.Max(0, position - ffmpeg.av_rescale(first - phase, Rate, rate));
                    afterSeek = false;
                }
            }
            int inputCount = frame != null ? frame->nb_samples : 0;
            int capacity = Math.Max(1, Check(ffmpeg.swr_get_out_samples(swr, inputCount), "size resampler buffer"));
            if (converted.Length < checked(capacity * 2)) converted = new float[capacity * 2];
            int got;
            fixed (float* dest = converted)
            {
                byte* plane = (byte*)dest;
                got = Check(ffmpeg.swr_convert(swr, &plane, capacity, frame != null ? frame->extended_data : null, inputCount), "convert PCM");
            }
            if (frame != null) decoder.Advance();
            else if (got == 0 && changed) ResetResampler();
            else if (got == 0) drainComplete = true;
            int discard = (int)Math.Min(skip, got); skip -= discard;
            begin = discard * 2; end = got * 2;
            if (begin < end) return true;
        }
        return false;
    }

    private void ResetResampler()
    {
        fixed (SwrContext** p = &swr) ffmpeg.swr_free(p);
        fixed (AVChannelLayout* saved = &layout) ffmpeg.av_channel_layout_uninit(saved);
    }

    public void Dispose() { ResetResampler(); decoder.Dispose(); }
}
