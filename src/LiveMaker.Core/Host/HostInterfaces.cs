using LiveMaker.Core.Archive;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Host;

public sealed record TextMeasureRequest(string Text, string FontName, int FontHeight, int Width, int LineSpace = 0)
{
    public SceneObject? Owner { get; init; }
    public SceneObject? StyleOwner { get; init; } // measure an individual menu label with its control's style
}
public readonly record struct TextMetrics(int CaretX, int CaretY, int LineHeight, int Height)
{
    public int Width { get; init; }
}
public sealed record TextPageRequest(TpWord Text, IReadOnlyList<PlayedGlyph> Glyphs, SceneObject Owner, int Start, int End);
public interface ITextMeasurer
{
    TextMetrics Measure(TextMeasureRequest request);
    int FontScale => 100;
    float LineSpace(SceneObject owner) => owner.Get(PropertyType.PR_LINESPACE).AsInt();
    /// <summary>Token indices at the beginning of overflow pages, excluding Start. Events are never executed by layout.</summary>
    IReadOnlyList<int> PageBreaks(TextPageRequest request) => HeadlessTextMeasurer.Paginate(request);
    IReadOnlyList<int> RowStarts(TextPageRequest request) => HeadlessTextMeasurer.Rows(request);
}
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
    /// <summary>Fade the existing voice, optionally transferring it to the retiring Sound's new name.</summary>
    bool FadeOut(string name, double durationMs, string? retiringName = null) => false;
    AudioPlayback GetPlayback(string name);
    void Update(long now);
}

/// <summary>Operations with effects outside the VM; a headless host never opens applications or writes game files.</summary>
public partial interface ISystemHost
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
    internal static IReadOnlyList<int> Rows(TextPageRequest request)
    {
        var result = new List<int> { request.Start }; var text = new System.Text.StringBuilder(); int previousY = 0;
        var measure = new HeadlessTextMeasurer(); var owner = request.Owner;
        for (var i = request.Start; i < request.End; i++)
        {
            var token = request.Glyphs[i];
            var value = token.Glyph switch { CharacterGlyph c => c.Character.Text, VariableGlyph { IsHistory: false } => token.Value,
                ImageGlyph => "\uFFFC", ReturnGlyph { Kind: TextBreak.Line } => "\n", _ => "" };
            text.Append(value);
            var m = measure.Measure(new(text.ToString(), "", owner.Get(PropertyType.PR_FONTHEIGHT).AsInt(), owner.Get(PropertyType.PR_WIDTH).AsInt(), owner.Get(PropertyType.PR_LINESPACE).AsInt()));
            if (m.CaretY > previousY)
            {
                int start = value is "\n" or "\r\n" ? i + 1 : i;
                if (start < request.End && start > result[^1]) result.Add(start);
            }
            previousY = m.CaretY;
        }
        return result;
    }
    internal static IReadOnlyList<int> Paginate(TextPageRequest request)
    {
        var result = new List<int>();
        var owner = request.Owner;
        var width = owner.Get(PropertyType.PR_WIDTH).AsInt(); var height = owner.Get(PropertyType.PR_HEIGHT).AsInt();
        if (width <= 0 || height <= 0) return result;
        var font = Math.Max(1, Math.Abs(owner.Get(PropertyType.PR_FONTHEIGHT).AsInt()));
        var spacing = owner.Get(PropertyType.PR_LINESPACE).AsInt();
        float x = 0, y = 0, lineHeight = font;
        int lineStart = request.Start;
        for (var i = request.Start; i < request.End; i++)
        {
            var token = request.Glyphs[i]; var glyph = token.Glyph;
            if (glyph is VariableGlyph { IsHistory: true }) continue;
            var text = token.Value ?? (glyph as CharacterGlyph)?.Character.Text ?? (glyph is ImageGlyph ? "\uFFFC" : "");
            int d = glyph switch { CharacterGlyph c => c.Decorator, VariableGlyph v => v.Decorator, _ => -1 };
            float size = d >= 0 && d < request.Text.Decorators.Count && request.Text.Decorators[d].Unknown4 is > 0 and < 4096
                ? request.Text.Decorators[d].Unknown4 : font;
            var advance = text.EnumerateRunes().Sum(r => r.IsAscii ? size / 2 : size);
            if (text.Length == 1 && (char.IsHighSurrogate(text[0]) || char.GetUnicodeCategory(text[0]) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark)) advance = 0;
            bool newline = glyph is ReturnGlyph { Kind: TextBreak.Line } || text is "\n" or "\r\n";
            if (x > 0 && x + advance > width)
            { y += lineHeight + spacing; x = 0; lineHeight = font; lineStart = text.Length == 1 && char.IsLowSurrogate(text[0]) ? i - 1 : i; }
            lineHeight = Math.Max(lineHeight, size);
            if (y > 0 && y + lineHeight > height) { result.Add(lineStart); y = 0; }
            if (newline) { y += lineHeight + spacing; x = 0; lineHeight = font; lineStart = i + 1; }
            else x += advance;
        }
        return result.Where(i => i > request.Start && i < request.End).Distinct().ToArray();
    }
    public TextMetrics Measure(TextMeasureRequest request)
    {
        var height = Math.Max(1, Math.Abs(request.FontHeight)); var x = 0; var y = 0; var maximumWidth = 0;
        foreach (var rune in request.Text.EnumerateRunes())
        {
            if (rune.Value == '\r') continue;
            if (rune.Value == '\n') { maximumWidth = Math.Max(maximumWidth, x); x = 0; y += height + request.LineSpace; continue; }
            var width = rune.IsAscii ? Math.Max(1, height / 2) : height;
            if (request.Width > 0 && x > 0 && x + width > request.Width) { maximumWidth = Math.Max(maximumWidth, x); x = 0; y += height + request.LineSpace; }
            x += width;
        }
        return new(x, y, height, request.Text.Length == 0 ? 0 : y + height) { Width = Math.Max(maximumWidth, x) };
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
