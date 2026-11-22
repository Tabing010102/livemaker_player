using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using LiveMaker.Media.Audio;

namespace LiveMaker.Media.Video;

public sealed record MediaInfo(double DurationMs, int Width, int Height, bool HasAudio)
{
    public bool HasVideo => Width > 0 && Height > 0;
    public bool MonoAudio { get; init; }
}
public sealed record FfmpegAsset(string Path, MediaInfo Info);

/// <summary>Optional, independently installed ffmpeg/ffprobe. No shell and no platform codec dependency.</summary>
public sealed class FfmpegBackend : IDisposable
{
    private readonly string directory;
    private readonly string? ffmpeg, ffprobe;
    private readonly Dictionary<string, FfmpegAsset> assets = new(StringComparer.Ordinal);
    public bool Available => ffmpeg is not null && ffprobe is not null;
    public string? LastError { get; private set; }
    public Action<string>? Diagnostic { get; init; }

    public FfmpegBackend(string cacheDirectory, string? executable = null, string? probeExecutable = null)
    {
        directory = Path.Combine(cacheDirectory, "media-" + Guid.NewGuid().ToString("N"));
        ffmpeg = Locate(executable ?? Environment.GetEnvironmentVariable("LM_FFMPEG"), "ffmpeg");
        string? sibling = ffmpeg is null ? null : Path.Combine(Path.GetDirectoryName(ffmpeg)!, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
        ffprobe = Locate(probeExecutable ?? Environment.GetEnvironmentVariable("LM_FFPROBE") ?? (File.Exists(sibling) ? sibling : null), "ffprobe");
    }
    private static string? Locate(string? explicitPath, string name)
    {
        if (!string.IsNullOrEmpty(explicitPath)) return File.Exists(explicitPath) ? Path.GetFullPath(explicitPath) : null;
        string file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        string local = Path.Combine(AppContext.BaseDirectory, "media", file);
        if (File.Exists(local)) return local;
        foreach (string part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string path = Path.Combine(part, file);
            if (File.Exists(path)) return Path.GetFullPath(path);
        }
        return null;
    }
    public FfmpegAsset? Prepare(ReadOnlyMemory<byte> bytes)
    {
        if (!Available) { ReportError("Optional ffmpeg/ffprobe backend is unavailable."); return null; }
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes.Span));
        if (assets.TryGetValue(hash, out var cached)) return cached;
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, hash + ".media");
        File.WriteAllBytes(path, bytes.ToArray());
        try
        {
            using var process = Start(ffprobe!, ["-v", "error", "-show_entries", "format=duration:stream=codec_type,width,height,duration,channels", "-of", "json", path]);
            Task<string> output = process.StandardOutput.ReadToEndAsync(), errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(5000)) { process.Kill(true); throw new TimeoutException("ffprobe timed out."); }
            string json = output.GetAwaiter().GetResult();
            if (process.ExitCode != 0) throw new InvalidDataException(errors.GetAwaiter().GetResult());
            using var doc = JsonDocument.Parse(json);
            double seconds = 0; int width = 0, height = 0; bool audio = false, mono = false;
            static double Duration(JsonElement value) => value.TryGetProperty("duration", out var d) && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : 0;
            if (doc.RootElement.TryGetProperty("format", out var format)) seconds = Duration(format);
            if (doc.RootElement.TryGetProperty("streams", out var streams))
                foreach (var stream in streams.EnumerateArray())
                {
                    seconds = Math.Max(seconds, Duration(stream));
                    if (!audio && stream.GetProperty("codec_type").GetString() == "audio")
                    { audio = true; mono = stream.TryGetProperty("channels", out var channels) && channels.GetInt32() == 1; }
                    if (width == 0 && stream.GetProperty("codec_type").GetString() == "video")
                    { width = stream.GetProperty("width").GetInt32(); height = stream.GetProperty("height").GetInt32(); }
                }
            if (seconds <= 0 || seconds > 86400 || width < 0 || height < 0 || (long)width * height > 16777216) throw new InvalidDataException("Unsupported media timeline or dimensions.");
            var asset = new FfmpegAsset(path, new(seconds * 1000, width, height, audio) { MonoAudio = mono });
            assets.Add(hash, asset); LastError = null; return asset;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or System.ComponentModel.Win32Exception or JsonException)
        { ReportError(ex.Message); File.Delete(path); return null; }
    }
    private void ReportError(string message) { if (LastError != message) Diagnostic?.Invoke(message); LastError = message; }
    public AudioClip Audio(FfmpegAsset asset)
    {
        long frames = checked((long)Math.Ceiling(asset.Info.DurationMs * 48));
        return asset.Info.HasAudio ? new ProgressiveAudio(48000, 2, frames,
            () => new ExternalPcm(OpenAudio(asset)), warmStart: false).ToClip() : AudioClip.Silence(48000, frames);
    }
    private FfmpegPipe OpenAudio(FfmpegAsset asset) => new(ffmpeg!, ["-nostdin", "-v", "error", "-threads", "1", "-i", asset.Path,
        "-map", "0:a:0", "-vn", "-af", asset.Info.MonoAudio ? "pan=stereo|c0=c0|c1=c0,apad" : "apad", "-t", Seconds(asset.Info.DurationMs), "-ar", "48000", "-ac", "2", "-f", "f32le", "pipe:1"]);
    internal FfmpegPipe OpenVideo(FfmpegAsset asset, long frame) => new(ffmpeg!, ["-nostdin", "-v", "error", "-threads", "1", "-i", asset.Path,
        "-ss", (frame / 30.0).ToString("R", CultureInfo.InvariantCulture), "-map", "0:v:0", "-an", "-vf", "fps=30", "-pix_fmt", "rgba", "-f", "rawvideo", "pipe:1"]);
    private static string Seconds(double ms) => (ms / 1000).ToString("R", CultureInfo.InvariantCulture);
    internal static Process Start(string executable, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new IOException("Could not start media decoder.");
    }
    public void Dispose()
    {
        // Hosts must stop their workers before disposing the backend.
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
    private sealed class ExternalPcm(FfmpegPipe pipe) : IPcmDecoder
    {
        public int Read(float[] samples, int offset, int count)
        {
            var bytes = new byte[checked(count * sizeof(float))];
            int read = pipe.Read(bytes);
            if (read % 8 != 0) throw new InvalidDataException("Incomplete ffmpeg PCM frame.");
            MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, read)).CopyTo(samples.AsSpan(offset));
            return read / sizeof(float);
        }
        public void Dispose() => pipe.Dispose();
    }
}

internal sealed class FfmpegPipe : IDisposable
{
    private readonly Process process;
    private readonly Task<string> errors;
    public FfmpegPipe(string executable, IEnumerable<string> args)
    { process = FfmpegBackend.Start(executable, args); errors = process.StandardError.ReadToEndAsync(); }
    public int Read(byte[] output)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        int read = 0;
        try
        {
            while (read < output.Length)
            {
                int count = process.StandardOutput.BaseStream.ReadAsync(output.AsMemory(read), timeout.Token).AsTask().GetAwaiter().GetResult();
                if (count == 0) break;
                read += count;
            }
            if (read == 0 && process.HasExited && process.ExitCode != 0) throw new InvalidDataException(errors.GetAwaiter().GetResult());
            return read;
        }
        catch (OperationCanceledException) { throw new IOException("ffmpeg output timed out."); }
    }
    public void Dispose()
    {
        if (!process.HasExited) process.Kill(true);
        process.WaitForExit(5000); process.Dispose();
    }
}
