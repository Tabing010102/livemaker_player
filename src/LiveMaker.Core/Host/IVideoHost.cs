using LiveMaker.Core.Imaging;

namespace LiveMaker.Core.Host;

public readonly record struct VideoSize(int Width, int Height);
public interface IVideoHost : IAudioHost
{
    VideoSize GetSize(string name);
    VideoSize ProbeSize(ReadOnlyMemory<byte> data) => default;
    /// <summary>Presentation-thread pixels, valid until the next frame request for this Movie.</summary>
    RgbaImage? GetFrame(string name);
    /// <summary>A changed revision on the same image requires a texture update. Immutable image hosts need no counter.</summary>
    RgbaImage? GetFrame(string name, out long revision) { revision = 0; return GetFrame(name); }
}

/// <summary>Unavailable optional media behaves like a missing source: stopped, no synthetic end event.</summary>
public sealed class NullVideoHost : IVideoHost
{
    public void Load(string name, string source, ReadOnlyMemory<byte> data, long now) { }
    public void Play(string name, bool repeat, long now, double fadeInMs = 0) { }
    public void Stop(string name) { }
    public void SetPaused(string name, bool paused, long now) { }
    public void Seek(string name, double positionMs, long now) { }
    public void SetVolume(string name, double volume, double balance) { }
    public AudioPlayback GetPlayback(string name) => default;
    public void Update(long now) { }
    public VideoSize GetSize(string name) => default;
    public RgbaImage? GetFrame(string name) => null;
}
