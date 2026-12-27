using FFmpeg.AutoGen;
using LiveMaker.Media.Audio;
using System.Runtime.InteropServices;

namespace LiveMaker.Media.Video;

public sealed record MediaInfo(double DurationMs, int Width, int Height, bool HasAudio, bool MonoAudio)
{
    public bool HasVideo => Width > 0 && Height > 0;
}

public sealed class FfmpegAsset
{
    internal FfmpegAsset(ReadOnlyMemory<byte> bytes, MediaInfo info, int audio, int video)
        => (Bytes, Info, AudioIndex, VideoIndex) = (bytes, info, audio, video);
    internal ReadOnlyMemory<byte> Bytes { get; }
    public MediaInfo Info { get; }
    internal long OutputFrames => checked((long)Math.Ceiling(Info.DurationMs * 48));
    internal int AudioIndex { get; }
    internal int VideoIndex { get; }
}

/// <summary>Process-local bindings; only active assets and the bounded audio LRU retain compressed bytes.</summary>
public sealed class FfmpegBackend
{
    public bool Available { get; }
    public string? LastError { get; private set; }
    internal Action<string>? Diagnostic { get; }

    public FfmpegBackend(string? directory = null, Action<string>? diagnostic = null)
    {
        Diagnostic = diagnostic;
        LastError = FfmpegLibraries.Initialize(directory ?? Environment.GetEnvironmentVariable("LM_FFMPEG_DIR") ?? DefaultDirectory());
        Available = LastError is null;
        if (LastError is not null) Diagnostic?.Invoke(LastError);
    }

    private static string DefaultDirectory()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "media");
        if (!OperatingSystem.IsMacOS() || Directory.Exists(bundled)) return bundled;
        var prefix = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "/opt/homebrew" : "/usr/local";
        return Path.Combine(prefix, "opt/ffmpeg/lib");
    }

    public unsafe FfmpegAsset? Prepare(ReadOnlyMemory<byte> bytes, bool allowUnknownDuration = false)
    {
        if (!Available) return null;
        try
        {
            using var input = new FfmpegInput(bytes);
            var format = input.Format;
            double ms = format->duration * (1000.0 / ffmpeg.AV_TIME_BASE);
            int width = 0, height = 0, audio = -1, video = -1; bool mono = false;
            for (int i = 0; i < format->nb_streams; i++)
            {
                var stream = format->streams[i]; var p = stream->codecpar;
                if (stream->duration > 0) ms = Math.Max(ms, FfmpegInput.Milliseconds(stream->duration, stream->time_base));
                if (audio < 0 && p->codec_type == AVMediaType.AVMEDIA_TYPE_AUDIO) { audio = i; mono = p->ch_layout.nb_channels == 1; }
                if (video < 0 && p->codec_type == AVMediaType.AVMEDIA_TYPE_VIDEO)
                {
                    video = i; width = p->width; height = p->height;
                    if (width <= 0 || height <= 0 || (long)width * height > 16_777_216) throw new InvalidDataException("Unsupported video dimensions.");
                }
            }
            if (!double.IsFinite(ms) || ms <= 0)
            {
                if (!allowUnknownDuration) throw new InvalidDataException("Unsupported media duration.");
                ms = 0;
            }
            if (ms > 86_400_000) throw new InvalidDataException("Unsupported media duration.");
            LastError = null;
            return new(bytes, new(ms, width, height, audio >= 0, mono), audio, video);
        }
        catch (InvalidDataException ex)
        {
            if (LastError != ex.Message) Diagnostic?.Invoke(ex.Message);
            LastError = ex.Message; return null;
        }
    }

    public AudioClip Audio(FfmpegAsset asset)
    {
        long frames = asset.OutputFrames;
        return asset.Info.HasAudio ? new ProgressiveAudio(48000, 2, frames, () => new FfmpegPcm(asset, frames),
            warmStart: false, nativeSeek: true, retainedSourceBytes: asset.Bytes.Length, diagnostic: Diagnostic).ToClip() : AudioClip.Silence(48000, frames);
    }
}
