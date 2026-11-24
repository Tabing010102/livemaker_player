using FFmpeg.AutoGen;
using static LiveMaker.Media.Video.FfmpegInput;

namespace LiveMaker.Media.Video;

/// <summary>Single-stream packet/decoder pump, owned by a single worker. Drains delayed frames at demux EOF.</summary>
internal sealed unsafe class FfmpegDecoder : IDisposable
{
    private readonly FfmpegInput input;
    private readonly AVStream* stream;
    private AVCodecContext* codec;
    private AVPacket* packet;
    private AVFrame* frame;
    private readonly long origin;
    private readonly double defaultFrameMs;
    private bool draining;
    private int seekPrerollPackets;
    private double nextMs;
    public AVFrame* Frame => frame;
    public bool HasFrame { get; private set; }
    public bool HasTimestamp => HasFrame && frame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE;
    public double PositionMs { get; private set; }
    public double TickMs => Milliseconds(1, stream->time_base);
    public double SeekLimitMs => stream->duration > 0 ? Math.Max(0, Milliseconds(stream->duration - 1, stream->time_base)) : double.PositiveInfinity;
    public long FramesRead { get; private set; }

    public FfmpegDecoder(FfmpegAsset asset, int index)
    {
        input = new(asset.Bytes);
        try
        {
            if ((uint)index >= input.Format->nb_streams) throw new InvalidDataException("Media stream is no longer available.");
            stream = input.Format->streams[index];
            for (int i = 0; i < input.Format->nb_streams; i++)
                if (i != index) input.Format->streams[i]->discard = AVDiscard.AVDISCARD_ALL;
            var decoder = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);
            if (decoder == null) throw new InvalidDataException($"No FFmpeg decoder for {stream->codecpar->codec_id}.");
            codec = ffmpeg.avcodec_alloc_context3(decoder);
            frame = ffmpeg.av_frame_alloc(); packet = ffmpeg.av_packet_alloc();
            if (codec == null || frame == null || packet == null) throw new OutOfMemoryException();
            Check(ffmpeg.avcodec_parameters_to_context(codec, stream->codecpar), "copy codec parameters");
            codec->thread_count = 1; codec->pkt_timebase = stream->time_base;
            Check(ffmpeg.avcodec_open2(codec, decoder, null), "open decoder");
            var rate = ffmpeg.av_guess_frame_rate(input.Format, stream, null);
            defaultFrameMs = rate.num > 0 && rate.den > 0 ? 1000.0 * rate.den / rate.num : TickMs;
            // The old PCM pipe started with the first decoded sample. Keep this origin across seeks,
            // including delayed codecs where the first frame's PTS is later than stream.start_time.
            origin = stream->start_time != ffmpeg.AV_NOPTS_VALUE ? stream->start_time : 0;
            if (Advance() && frame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE)
            {
                origin = frame->best_effort_timestamp; nextMs -= PositionMs; PositionMs = 0;
            }
        }
        catch { Dispose(); throw; }
    }

    public bool Advance()
    {
        while (true)
        {
            int ret = ffmpeg.avcodec_receive_frame(codec, frame);
            if (ret >= 0)
            {
                PositionMs = frame->best_effort_timestamp == ffmpeg.AV_NOPTS_VALUE ? nextMs
                    : Milliseconds(frame->best_effort_timestamp - origin, stream->time_base);
                nextMs = PositionMs + (frame->duration > 0 ? Milliseconds(frame->duration, stream->time_base)
                    : frame->nb_samples > 0 && frame->sample_rate > 0 ? 1000.0 * frame->nb_samples / frame->sample_rate : defaultFrameMs);
                FramesRead++; seekPrerollPackets = 0; return HasFrame = true;
            }
            if (ret == ffmpeg.AVERROR_EOF) return HasFrame = false;
            if (ret != -ffmpeg.EAGAIN || draining) Check(ret, "receive frame");
            while (true)
            {
                ret = ffmpeg.av_read_frame(input.Format, packet);
                if (ret == ffmpeg.AVERROR_EOF)
                {
                    Check(ffmpeg.avcodec_send_packet(codec, null), "drain decoder"); draining = true; break;
                }
                Check(ret, "read packet");
                try
                {
                    if (packet->stream_index != stream->index) continue;
                    ret = ffmpeg.avcodec_send_packet(codec, packet);
                    // MPEG-PS seeks address PES packets; the first one can start inside an MP2 frame.
                    if (ret == ffmpeg.AVERROR_INVALIDDATA && seekPrerollPackets > 0) { seekPrerollPackets--; continue; }
                    Check(ret, "send packet"); break;
                }
                finally { ffmpeg.av_packet_unref(packet); }
            }
        }
    }

    public void Seek(double ms)
    {
        long offset = (long)Math.Floor(ms / TickMs);
        long ts = ms == 0 && stream->start_time != ffmpeg.AV_NOPTS_VALUE ? stream->start_time : origin + offset;
        if (stream->duration > 0 && stream->start_time != ffmpeg.AV_NOPTS_VALUE)
            ts = Math.Min(ts, stream->start_time + stream->duration - 1);
        Check(ffmpeg.av_seek_frame(input.Format, stream->index, ts, ffmpeg.AVSEEK_FLAG_BACKWARD), "seek to preceding keyframe");
        ffmpeg.avcodec_flush_buffers(codec);
        draining = false; seekPrerollPackets = 16; nextMs = Milliseconds(ts - origin, stream->time_base); Advance();
    }

    public void Dispose()
    {
        fixed (AVFrame** p = &frame) ffmpeg.av_frame_free(p);
        fixed (AVPacket** p = &packet) ffmpeg.av_packet_free(p);
        fixed (AVCodecContext** p = &codec) ffmpeg.avcodec_free_context(p);
        input.Dispose();
    }
}
