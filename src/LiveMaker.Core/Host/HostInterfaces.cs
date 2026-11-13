using LiveMaker.Core.Archive;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Host;

public sealed record TextMeasureRequest(string Text, string FontName, int FontHeight, int Width, int LineSpace = 0)
{
    public SceneObject? Owner { get; init; }
}
public readonly record struct TextMetrics(int CaretX, int CaretY, int LineHeight, int Height);
public interface ITextMeasurer { TextMetrics Measure(TextMeasureRequest request); }
public interface IScreenCapture { RgbaImage? Capture(int width, int height, bool backSurface); }
public readonly record struct AudioPlayback(double DurationMs, double PositionMs, bool Playing, bool Paused, double RepeatPositionMs);
public interface IAudioHost
{
    void Load(string name, string source, ReadOnlyMemory<byte> data, long now);
    void Play(string name, bool repeat, long now, double fadeInMs = 0);
    void Stop(string name);
    void SetPaused(string name, bool paused, long now);
    void Seek(string name, double positionMs, long now);
    /// <summary>Volume is 0..1, balance is -1..1; script property units are converted by the VM.</summary>
    void SetVolume(string name, double volume, double balance);
    void SetRepeat(string name, bool repeat, double? positionMs = null) { }
    bool FadeOut(string name, double durationMs) => false;
    AudioPlayback GetPlayback(string name);
    void Update(long now);
}

/// <summary>Operations with effects outside the VM; a headless host never opens applications or writes game files.</summary>
public interface ISystemHost
{
    IReadOnlyList<DisplayMode> DisplayModes { get; }
    string GetSaveCaption(int slot);
    bool OpenUrl(string url);
    bool SetWallPaper(string source, int placement);
    bool ExtractFile(IReadOnlyList<string> sources, bool confirmOverwrite, string destination);
    bool CopyFile(GameFileSystem files, string source, string destination);
}
public readonly record struct DisplayMode(int Width, int Height, int BitsPerPixel = 32, int RefreshRate = 60);

public sealed class HeadlessTextMeasurer : ITextMeasurer
{
    public TextMetrics Measure(TextMeasureRequest request)
    {
        var height = Math.Max(1, Math.Abs(request.FontHeight)); var x = 0; var y = 0;
        foreach (var rune in request.Text.EnumerateRunes())
        {
            if (rune.Value == '\r') continue;
            if (rune.Value == '\n') { x = 0; y += height + request.LineSpace; continue; }
            var width = rune.IsAscii ? Math.Max(1, height / 2) : height;
            if (request.Width > 0 && x > 0 && x + width > request.Width) { x = 0; y += height + request.LineSpace; }
            x += width;
        }
        return new(x, y, height, y + height);
    }
}
public sealed class HeadlessScreenCapture : IScreenCapture
{
    public RgbaImage? Capture(int width, int height, bool backSurface) => null;
}
public sealed class HeadlessSystemHost(int width = 800, int height = 600) : ISystemHost
{
    public IReadOnlyList<DisplayMode> DisplayModes { get; } = [new(width, height)];
    public string GetSaveCaption(int slot) => "";
    public bool OpenUrl(string url) => false;
    public bool SetWallPaper(string source, int placement) => false;
    public bool ExtractFile(IReadOnlyList<string> sources, bool confirmOverwrite, string destination) => false;
    public bool CopyFile(GameFileSystem files, string source, string destination)
    {
        if (!destination.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || !files.Exists(source)) return false;
        files.WriteAllBytes(destination, files.ReadAllBytes(source)); return true;
    }
}
