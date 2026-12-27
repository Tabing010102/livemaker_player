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
        public bool Repeat;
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
        track.Repeat = repeat;
        double ms = GetPlayback(name).PositionMs;
        if (track.Frames is { } frames) frames.Seek(ms, repeat);
        else track.Frames = new(backend, track.Asset, ms, repeat);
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
    public void SetRepeat(string name, bool repeat, double? positionMs = null)
    {
        audio.SetRepeat(Key(name), repeat);
        if (!tracks.TryGetValue(name, out var track) || track.Repeat == repeat) return;
        track.Repeat = repeat; track.Frames?.SetRepeat(repeat);
    }
    public bool FadeOut(string name, double durationMs, string? retiringName = null) => audio.FadeOut(Key(name), durationMs);
    public AudioPlayback GetPlayback(string name) => audio.GetPlayback(Key(name));
    public void Update(long now) => audio.Update(now);
    public VideoSize GetSize(string name) => tracks.TryGetValue(name, out var track) ? new(track.Asset.Info.Width, track.Asset.Info.Height) : default;
    public VideoSize ProbeSize(ReadOnlyMemory<byte> data) => backend.Prepare(data) is { Info.HasVideo: true } asset ? new(asset.Info.Width, asset.Info.Height) : default;
    public RgbaImage? GetFrame(string name) => GetFrame(name, out _);
    public RgbaImage? GetFrame(string name, out long revision)
    {
        revision = 0;
        if (!tracks.TryGetValue(name, out var track)) return null;
        double ms = GetPlayback(name).PositionMs;
        track.Frames ??= new(backend, track.Asset, ms, track.Repeat);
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
    internal Task PictureWorker(string name) => tracks[name].Frames!.Completion;

    private sealed class VideoFrames : IDisposable
    {
        private enum Producer { Running, Drained, Stopped }
        private readonly object gate = new();
        private readonly CancellationTokenSource cancellation = new();
        private readonly FfmpegBackend backend;
        private readonly FfmpegAsset asset;
        private Task worker;
        private Producer producer;
        private double requested, nextMs;
        private int generation;
        private long seeks, decoded, reads;
        private readonly VideoSize size;
        // One producer-owned native buffer, one presentation-thread image and hence one texture per Movie.
        // A non-null pending transfers read access to Get: the worker cannot overwrite or free it.
        private FfmpegPicture? pending;
        private double pendingMs;
        private bool firstReadDone, deferredFirstPaint, repeat;
        public RgbaImage? Display { get; private set; }
        private long revision;
        private double position = -1;
        public double PositionMs { get { lock (gate) return position; } }
        public (long, long, long) Statistics { get { lock (gate) return (seeks, decoded, reads); } }
        public Task Completion { get { lock (gate) return worker; } }
        public VideoFrames(FfmpegBackend backend, FfmpegAsset asset, double initialMs, bool repeat)
        {
            (this.backend, this.asset, this.repeat) = (backend, asset, repeat);
            size = new(asset.Info.Width, asset.Info.Height);
            requested = initialMs; generation = initialMs > 0 ? 1 : 0;
            worker = StartProducer();
        }
        private Task StartProducer()
        {
            producer = Producer.Running;
            return Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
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
                    Monitor.Pulse(gate); // including the last frame: its native surface is now safe to release
                }
                else if (requested >= nextMs) Monitor.Pulse(gate);
                currentRevision = revision;
                return Display;
            }
        }
        private bool WaitForFirstRead()
        {
            long start = Stopwatch.GetTimestamp();
            while (!firstReadDone && producer == Producer.Running && !cancellation.IsCancellationRequested)
            {
                int remainingMs = (int)(FirstFrameWaitMs - Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (remainingMs <= 0) return false;
                Monitor.Wait(gate, remainingMs);
            }
            return true;
        }
        public void SetRepeat(bool value) { lock (gate) { repeat = value; Monitor.Pulse(gate); } }
        public void Seek(double ms, bool? newRepeat = null)
        {
            lock (gate) { if (newRepeat is { } value) repeat = value; Reposition(ms); }
        }
        private void Reposition(double ms)
        {
            // Discard only unpublished work. The last presented picture and its revision survive the seek.
            pending = null; firstReadDone = false; requested = ms; generation++;
            if (producer == Producer.Drained) worker = StartProducer(); else Monitor.Pulse(gate);
        }
        private void Run()
        {
            int decodingGeneration = 0;
            long previousDecoded = decoded;
            bool drained = false;
            FfmpegPicture? picture = null;
            try
            {
                picture = new(asset);
                Func<bool> superseded = () => Volatile.Read(ref generation) != decodingGeneration;
                while (true)
                {
                    double target; bool seek;
                    lock (gate)
                    {
                        while (!cancellation.IsCancellationRequested && decodingGeneration == generation && (pending is not null || requested < nextMs))
                        {
                            if (!repeat && pending is null && double.IsPositiveInfinity(nextMs)) { drained = true; return; }
                            Monitor.Wait(gate);
                        }
                        if (cancellation.IsCancellationRequested) return;
                        seek = decodingGeneration != generation; decodingGeneration = generation; target = requested;
                    }
                    if (seek) picture.Seek(target);
                    double ms = picture.ReadThrough(target, cancellation.Token, superseded);
                    lock (gate)
                    {
                        if (seek) seeks++; reads++; decoded = previousDecoded + picture.Decoded;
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
                lock (gate) pending = null; // cancellation can withdraw an unread frame, never free it during a copy
                picture?.Dispose();
                lock (gate)
                {
                    producer = drained ? Producer.Drained : Producer.Stopped;
                    // A seek/replay may have arrived while closing FFmpeg outside the mailbox lock.
                    if (drained && decodingGeneration != generation && !cancellation.IsCancellationRequested) worker = StartProducer();
                    Monitor.PulseAll(gate);
                }
            }
        }
        public void Dispose()
        {
            lock (gate) { cancellation.Cancel(); Monitor.Pulse(gate); }
            _ = Completion.ContinueWith(_ => cancellation.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
