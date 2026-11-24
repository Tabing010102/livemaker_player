using System.Diagnostics;
using LiveMaker.Core.Host;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Audio;

namespace LiveMaker.Media.Video;

/// <summary>Video follows the mixer's consumed-sample clock, including pause, seek, loop and underrun.</summary>
public sealed class FfmpegVideoHost(FfmpegBackend backend, MixerAudioHost audio) : IVideoHost, IDisposable
{
    private sealed class Track(FfmpegAsset asset)
    {
        public FfmpegAsset Asset { get; } = asset;
        public VideoFrames? Frames;
    }
    private readonly Dictionary<string, Track> tracks = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Task> retiring = [];
    private const int FirstFrameWaitMs = 100;
    /// <summary>Presentation-thread notification: a retired Movie's image will never be reused.</summary>
    public Action<RgbaImage>? ImageInvalidated { get; set; }
    public Action<string>? DebugDiagnostic { get; init; }
    private static string Key(string name) => "\x04video:" + name;
    public void Load(string name, string source, ReadOnlyMemory<byte> data, long now)
    {
        Stop(name);
        if (backend.Prepare(data) is not { Info.HasVideo: true } asset) return;
        tracks[name] = new(asset);
        audio.LoadClip(Key(name), backend.Audio(asset));
    }
    public void Play(string name, bool repeat, long now, double fadeInMs = 0)
    {
        if (!tracks.TryGetValue(name, out var track)) return;
        audio.Play(Key(name), repeat, now, fadeInMs);
        if (track.Frames is { } frames) frames.Seek(GetPlayback(name).PositionMs);
        else track.Frames = new(backend, track.Asset, GetPlayback(name).PositionMs);
    }
    public void Stop(string name)
    { if (tracks.Remove(name, out var track)) Retire(track.Frames); audio.Stop(Key(name)); }
    private void Retire(VideoFrames? frames)
    {
        if (frames is null) return;
        frames.Dispose(); retiring.RemoveAll(t => t.IsCompleted); retiring.Add(frames.Completion);
        if (frames.Display is { } image) ImageInvalidated?.Invoke(image);
    }
    public void SetPaused(string name, bool paused, long now) => audio.SetPaused(Key(name), paused, now);
    public void Seek(string name, double positionMs, long now)
    {
        audio.Seek(Key(name), positionMs, now);
        if (tracks.TryGetValue(name, out var track)) track.Frames?.Seek(GetPlayback(name).PositionMs);
    }
    public void SetVolume(string name, double volume, double balance) => audio.SetVolume(Key(name), volume, balance);
    public void SetRepeat(string name, bool repeat, double? positionMs = null) => audio.SetRepeat(Key(name), repeat);
    public bool FadeOut(string name, double durationMs) => audio.FadeOut(Key(name), durationMs);
    public AudioPlayback GetPlayback(string name) => audio.GetPlayback(Key(name));
    public void Update(long now) => audio.Update(now);
    public VideoSize GetSize(string name) => tracks.TryGetValue(name, out var track) ? new(track.Asset.Info.Width, track.Asset.Info.Height) : default;
    public RgbaImage? GetFrame(string name) => GetFrame(name, out _);
    public RgbaImage? GetFrame(string name, out long revision)
    {
        revision = 0;
        if (!tracks.TryGetValue(name, out var track)) return null;
        double ms = GetPlayback(name).PositionMs;
        track.Frames ??= new(backend, track.Asset, ms);
        var image = track.Frames.Get(ms, out revision, out bool firstWaitExpired);
        if (firstWaitExpired) DebugDiagnostic?.Invoke($"Movie '{name}': first frame still decoding after {FirstFrameWaitMs} ms.");
        return image;
    }
    public double GetFramePositionMs(string name) => tracks.TryGetValue(name, out var track) ? track.Frames?.PositionMs ?? -1 : -1;
    public void Dispose()
    {
        foreach (string name in tracks.Keys.ToArray()) Stop(name);
        Task.WaitAll(retiring.ToArray()); retiring.Clear();
    }

    internal (long Seeks, long Decoded, long Reads) Statistics(string name) => tracks[name].Frames!.Statistics;

    private sealed class VideoFrames : IDisposable
    {
        private readonly object gate = new();
        private readonly CancellationTokenSource cancellation = new();
        private double requested, nextMs;
        private int generation;
        private long seeks, decoded, reads;
        private readonly VideoSize size;
        // One producer-owned native buffer, one presentation-thread image and hence one texture per Movie.
        // A non-null pending transfers read access to Get: the worker cannot overwrite or free it.
        private FfmpegPicture? pending;
        private double pendingMs;
        private bool firstReadDone, deferredFirstPaint, finished;
        public RgbaImage? Display { get; private set; }
        private long revision;
        private double position = -1;
        public double PositionMs { get { lock (gate) return position; } }
        public (long, long, long) Statistics { get { lock (gate) return (seeks, decoded, reads); } }
        public Task Completion { get; }
        public VideoFrames(FfmpegBackend backend, FfmpegAsset asset, double initialMs)
        {
            size = new(asset.Info.Width, asset.Info.Height);
            requested = initialMs; generation = initialMs > 0 ? 1 : 0;
            Completion = Task.Factory.StartNew(() => Run(backend, asset), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        public RgbaImage? Get(double ms, out long currentRevision, out bool firstWaitExpired)
        {
            lock (gate)
            {
                if (ms < requested) Reposition(ms); // mixer looped
                else requested = ms;
                // Give normal first paint a chance to show the picture. After the budget is spent,
                // later ticks just poll the mailbox, even if the demuxer stays stalled.
                firstWaitExpired = Display is null && !deferredFirstPaint && !WaitForFirstRead();
                if (firstWaitExpired) deferredFirstPaint = true;
                if (pending is not null)
                {
                    Display ??= new(size.Width, size.Height, new byte[size.Width * size.Height * 4]);
                    pending.CopyPixels(Display.Pixels);
                    position = pendingMs; revision++; pending = null;
                }
                if (requested >= nextMs) Monitor.Pulse(gate);
                currentRevision = revision;
                return Display;
            }
        }
        private bool WaitForFirstRead()
        {
            long start = Stopwatch.GetTimestamp();
            while (!firstReadDone && !finished && !cancellation.IsCancellationRequested)
            {
                int remainingMs = (int)(FirstFrameWaitMs - Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (remainingMs <= 0) return false;
                Monitor.Wait(gate, remainingMs);
            }
            return true;
        }
        public void Seek(double ms) { lock (gate) Reposition(ms); }
        private void Reposition(double ms)
        {
            // Discard only unpublished work. The last presented picture and its revision survive the seek.
            pending = null; firstReadDone = false; requested = ms; generation++; Monitor.Pulse(gate);
        }
        private void Run(FfmpegBackend backend, FfmpegAsset asset)
        {
            FfmpegPicture? picture = null;
            try
            {
                picture = new(asset);
                int decodingGeneration = 0;
                Func<bool> superseded = () => Volatile.Read(ref generation) != decodingGeneration;
                while (true)
                {
                    double target; bool seek;
                    lock (gate)
                    {
                        // At stream EOF nextMs is infinity. Sleep even as the longer audio stream continues.
                        while (!cancellation.IsCancellationRequested && decodingGeneration == generation && (pending is not null || requested < nextMs)) Monitor.Wait(gate);
                        if (cancellation.IsCancellationRequested) return;
                        seek = decodingGeneration != generation; decodingGeneration = generation; target = requested;
                    }
                    if (seek) picture.Seek(target);
                    double ms = picture.ReadThrough(target, cancellation.Token, superseded);
                    lock (gate)
                    {
                        if (seek) seeks++; reads++; decoded = picture.Decoded;
                        nextMs = picture.NextMs;
                        if (generation == decodingGeneration)
                        {
                            if (ms >= 0) { pending = picture; pendingMs = ms; }
                            if (!firstReadDone) { firstReadDone = true; Monitor.PulseAll(gate); }
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            { if (!cancellation.IsCancellationRequested) backend.Diagnostic?.Invoke(ex.Message); }
            finally
            {
                lock (gate) { pending = null; finished = true; Monitor.PulseAll(gate); }
                picture?.Dispose();
            }
        }
        public void Dispose()
        {
            lock (gate) { cancellation.Cancel(); Monitor.Pulse(gate); }
            _ = Completion.ContinueWith(_ => cancellation.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
