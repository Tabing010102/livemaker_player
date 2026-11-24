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
        track.Frames ??= new(backend, track.Asset, GetPlayback(name).PositionMs);
        return track.Frames.Get(GetPlayback(name).PositionMs);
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
        private RgbaImage? current;
        private double position = -1;
        public double PositionMs { get { lock (gate) return position; } }
        public (long, long, long) Statistics { get { lock (gate) return (seeks, decoded, reads); } }
        public Task Completion { get; }
        public VideoFrames(FfmpegBackend backend, FfmpegAsset asset, double initialMs)
        {
            requested = initialMs; generation = initialMs > 0 ? 1 : 0;
            Completion = Task.Factory.StartNew(() => Run(backend, asset), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        public RgbaImage? Get(double ms)
        {
            lock (gate)
            {
                if (ms < requested) Reposition(ms); // mixer looped
                else
                {
                    bool wake = requested < nextMs && ms >= nextMs;
                    requested = ms;
                    if (wake) Monitor.Pulse(gate);
                }
                return current;
            }
        }
        public void Seek(double ms) { lock (gate) Reposition(ms); }
        private void Reposition(double ms)
        {
            current = null; position = -1; requested = ms; generation++; Monitor.Pulse(gate);
        }
        private void Run(FfmpegBackend backend, FfmpegAsset asset)
        {
            try
            {
                using var picture = new FfmpegPicture(asset);
                int revision = 0;
                while (true)
                {
                    double target; bool seek;
                    lock (gate)
                    {
                        // At stream EOF nextMs is infinity. Sleep even as the longer audio stream continues.
                        while (!cancellation.IsCancellationRequested && revision == generation && requested < nextMs) Monitor.Wait(gate);
                        if (cancellation.IsCancellationRequested) return;
                        seek = revision != generation; revision = generation; target = requested;
                    }
                    if (seek) picture.Seek(target);
                    var (ms, image) = picture.ReadThrough(target, cancellation.Token, () => Volatile.Read(ref generation) != revision);
                    lock (gate)
                    {
                        if (seek) seeks++; reads++; decoded = picture.Decoded;
                        nextMs = picture.NextMs;
                        if (generation == revision && image is not null) { position = ms; current = image; }
                    }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            { if (!cancellation.IsCancellationRequested) backend.Diagnostic?.Invoke(ex.Message); }
        }
        public void Dispose()
        {
            lock (gate) { cancellation.Cancel(); Monitor.Pulse(gate); }
            _ = Completion.ContinueWith(_ => cancellation.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
