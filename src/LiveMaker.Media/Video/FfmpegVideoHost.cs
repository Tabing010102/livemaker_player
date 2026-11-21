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
        Retire(track.Frames); track.Frames = new(backend, track.Asset);
        audio.Play(Key(name), repeat, now, fadeInMs);
    }
    public void Stop(string name)
    { if (tracks.Remove(name, out var track)) Retire(track.Frames); audio.Stop(Key(name)); }
    private void Retire(VideoFrames? frames)
    {
        if (frames is null) return;
        frames.Dispose(); retiring.RemoveAll(t => t.IsCompleted); retiring.Add(frames.Completion);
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
    public RgbaImage? GetFrame(string name)
    {
        if (!tracks.TryGetValue(name, out var track)) return null;
        track.Frames ??= new(backend, track.Asset);
        return track.Frames.Get(GetPlayback(name).PositionMs);
    }
    public double GetFramePositionMs(string name) => tracks.TryGetValue(name, out var track) ? track.Frames?.PositionMs ?? -1 : -1;
    public void Dispose()
    {
        foreach (string name in tracks.Keys.ToArray()) Stop(name);
        Task.WaitAll(retiring.ToArray(), TimeSpan.FromSeconds(7)); retiring.Clear();
    }

    private sealed class VideoFrames : IDisposable
    {
        private sealed record Frame(long Index, RgbaImage Image);
        private readonly FfmpegBackend backend;
        private readonly FfmpegAsset asset;
        private readonly System.Collections.Concurrent.ConcurrentQueue<Frame> frames = new();
        private readonly CancellationTokenSource cancellation = new();
        private long requested;
        private long generation;
        private int disposed;
        private Frame? current;
        public double PositionMs => current is { } frame ? frame.Index * 1000.0 / 30 : -1;
        public Task Completion { get; }
        public VideoFrames(FfmpegBackend backend, FfmpegAsset asset)
        {
            this.backend = backend; this.asset = asset;
            Completion = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        public RgbaImage? Get(double ms)
        {
            long index = Index(ms);
            Volatile.Write(ref requested, index);
            if (current is not null && index < current.Index) current = null;
            while (frames.TryPeek(out var next) && next.Index <= index)
                if (frames.TryDequeue(out var ready)) current = ready;
            return current?.Image;
        }
        private long Index(double ms) => Math.Clamp((long)(ms * .03), 0, Math.Max(0, (long)Math.Ceiling(asset.Info.DurationMs * .03) - 1));
        public void Seek(double ms) { current = null; Volatile.Write(ref requested, Index(ms)); Interlocked.Increment(ref generation); }
        private void Run()
        {
            FfmpegPipe? pipe = null;
            long next = 0, lastTarget = -1, lastGeneration = -1;
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    long target = Volatile.Read(ref requested);
                    long revision = Volatile.Read(ref generation);
                    bool restart = pipe is null || revision != lastGeneration || target < lastTarget || target > next + 30;
                    lastTarget = target; lastGeneration = revision;
                    if (restart)
                    {
                        pipe?.Dispose(); while (frames.TryDequeue(out _)) { }
                        next = target; pipe = backend.OpenVideo(asset, next);
                    }
                    if (frames.Count >= 3 || next > target + 3) { cancellation.Token.WaitHandle.WaitOne(5); continue; }
                    var pixels = new byte[checked(asset.Info.Width * asset.Info.Height * 4)];
                    int read = pipe!.Read(pixels);
                    if (read == 0) { cancellation.Token.WaitHandle.WaitOne(10); continue; }
                    if (read != pixels.Length) throw new InvalidDataException("Truncated video frame.");
                    if (next >= Volatile.Read(ref requested)) frames.Enqueue(new(next, new(asset.Info.Width, asset.Info.Height, pixels)));
                    next++;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.ComponentModel.Win32Exception or InvalidOperationException)
            { if (!cancellation.IsCancellationRequested) backend.Diagnostic?.Invoke(ex.Message); }
            finally { pipe?.Dispose(); }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            cancellation.Cancel();
            _ = Completion.ContinueWith(_ => cancellation.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
