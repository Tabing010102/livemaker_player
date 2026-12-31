using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Localization;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

public sealed record SplashResult(string Image, long DisplayedMs, bool Skipped);

/// <summary>One startup phase on the presentation clock. The game starts at its own zero, even after a coarse virtual frame.</summary>
internal sealed class StartupPresentation
{
    private const int FadeMs = 300;
    private readonly Queue<TranslationSplash> pending;
    private Func<string, RgbaImage?>? load;
    private readonly Action<string> warning;
    private Action? startGame;
    private readonly List<SplashResult> finished = [];
    private TranslationSplash? slide;
    private SpriteItem? sprite;
    private readonly int width, height;
    private long started, now, fadeOut, epoch;
    private bool skipped;
    private double fadeFrom;

    public static StartupPresentation Create(IEnumerable<TranslationSplash>? slides, int width, int height, GameFileSystem files,
        Encoding encoding, Action<string> warning, Action startGame)
    {
        // Freeze resolution on the initial mount. Switching language during a multi-image intro cannot change its remaining images.
        var resolved = (slides ?? []).Select(s => s.Image).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(s => s, files.Resolve, StringComparer.OrdinalIgnoreCase);
        return new(slides, width, height, path =>
        {
            if (resolved[path] is not { } file) return null;
            byte[] bytes = files.ReadAllBytes(file);
            return bytes.AsSpan().StartsWith("Gale"u8) ? GalDecoder.Decode(bytes, encoding).Frames.FirstOrDefault()?.Composite : StandardImageCodec.Decode(bytes);
        }, warning, startGame);
    }

    public StartupPresentation(IEnumerable<TranslationSplash>? slides, int width, int height,
        Func<string, RgbaImage?> load, Action<string> warning, Action startGame)
    {
        pending = new(slides ?? []); this.load = load; this.warning = warning; this.width = width; this.height = height; this.startGame = startGame;
        Next(0);
    }
    public bool Playing => slide is not null;
    public long GameTime => Playing ? 0 : now - epoch;
    internal void Resume(long playback, long game) { slide = null; sprite = null; startGame = null; load = null; now = playback; epoch = playback - game; }
    public IReadOnlyList<SplashResult> Report => slide is null ? finished : [.. finished, new(slide.Image, now - started, skipped)];

    private void Next(long at)
    {
        while (pending.TryDequeue(out var next))
        {
            try
            {
                var image = load!(next.Image) ?? throw new InvalidDataException("Image missing or not decodable.");
                float ratio = Math.Min(1, Math.Min((float)width / image.Width, (float)height / image.Height));
                float w = image.Width * ratio, h = image.Height * ratio;
                sprite = new(image, new((width - w) / 2, (height - h) / 2, w, h));
                slide = next; started = at; fadeOut = at + FadeMs + next.DurationMs; fadeFrom = 1; skipped = false; return;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            { warning($"splash: {next.Image}: {ex.Message}"); }
        }
        slide = null; sprite = null; load = null; epoch = now; startGame!(); startGame = null;
    }

    public void Advance(long playbackMs)
    {
        now = playbackMs;
        while (slide is not null && now >= fadeOut + FadeMs)
        {
            long end = fadeOut + FadeMs;
            finished.Add(new(slide.Image, end - started, skipped)); Next(end);
        }
    }

    public void Skip()
    {
        if (!Playing || now >= fadeOut) return;
        fadeFrom = Opacity; fadeOut = now; skipped = true;
    }

    public void Input(PlayerInput input)
    {
        if (input.LeftPressed || input.PressedKeys.Any(k => k is (int)KeyboardKey.Enter or (int)KeyboardKey.Space or (int)KeyboardKey.Escape)) Skip();
    }
    private double Opacity => now < fadeOut ? Math.Min(1, (double)(now - started) / FadeMs) : fadeFrom * (1 - (double)(now - fadeOut) / FadeMs);
    public PresentationList? Scene => sprite is null ? null : new([sprite with { Alpha = (long)Math.Round(255 * Opacity) }]);
}
