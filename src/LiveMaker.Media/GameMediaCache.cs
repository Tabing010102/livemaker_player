using System.Text;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Diagnostics;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Media;

/// <summary>Resolved VFS images. GAL composites retain the decoder's layer visibility, color keys and opacity.</summary>
public sealed class GameMediaCache(GameFileSystem files, Encoding encoding)
{
    private static readonly RgbaImage missingImage = new(8, 8, new byte[8 * 8 * 4]);
    private readonly Dictionary<string, IReadOnlyList<RgbaImage>> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LpmDocument> menus = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> missing = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> revisions = new(StringComparer.OrdinalIgnoreCase);
    private long translationRevision = files.TranslationRevision;
    private void CheckLanguage()
    {
        if (translationRevision == files.TranslationRevision) return;
        var released = new HashSet<RgbaImage>(ReferenceEqualityComparer.Instance);
        foreach (var image in images.Values.SelectMany(frames => frames).Concat(strips.SelectMany(pair => pair.Value.Values)))
            if (released.Add(image)) ImageInvalidated?.Invoke(image);
        images.Clear(); menus.Clear(); missing.Clear(); revisions.Clear(); strips.Clear(); translationRevision = files.TranslationRevision;
    }
    private readonly ConditionalWeakTable<RgbaImage, Dictionary<(int Count, int Index), RgbaImage>> strips = new();
    public Action<string>? Diagnostic { get; set; }
    /// <summary>Allows a render-thread host to release uploaded textures before the language cache is replaced.</summary>
    public Action<RgbaImage>? ImageInvalidated { get; set; }
    public int DecodedImages { get; private set; }
    private long hits, misses;
    public Action<MediaOperation>? Operation { get; set; }
    public CacheStatistics Statistics => new(images.Count, images.Values.SelectMany(v => v).Sum(i => (long)i.Pixels.Length)
        + strips.Sum(p => p.Value.Values.Sum(i => (long)i.Pixels.Length)), hits, misses, 0);
    public RgbaImage? TransitionMask(string source)
    {
        var image = Image(source);
        return ReferenceEquals(image, missingImage) ? null : image;
    }
    public RgbaImage? Image(string source, int index = 0)
    {
        CheckLanguage();
        if (source.Length == 0 || source.StartsWith('$')) return null;
        var key = GamePath.ParseReference(source).Path;
        byte[]? current = null;
        if (source.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || source.StartsWith("save:", StringComparison.OrdinalIgnoreCase))
        {
            if (!files.Exists(source)) { images.Remove(key); if (missing.Add(source)) Diagnostic?.Invoke(source); return missingImage; }
            missing.Remove(source);
            current = files.ReadAllBytes(source);
            var hash = Convert.ToHexString(SHA256.HashData(current));
            if (revisions.GetValueOrDefault(key) != hash) { images.Remove(key); revisions[key] = hash; }
        }
        if (!images.TryGetValue(key, out var frames))
        {
            misses++;
            long started = Stopwatch.GetTimestamp();
            if (!files.Exists(source)) { if (missing.Add(source)) Diagnostic?.Invoke(source); return missingImage; }
            var data = current ?? files.ReadAllBytes(source);
            if (data.AsSpan().StartsWith("LiveCinema"u8) || data.AsSpan().StartsWith("LiveMotion"u8)) return null;
            frames = data.AsSpan().StartsWith("Gale"u8)
                ? GalDecoder.Decode(data, encoding).Frames.Select(f => f.Composite).ToArray()
                : [StandardImageCodec.Decode(data)];
            images[key] = frames; DecodedImages++;
            Operation?.Invoke(new("image-decode", source, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        }
        else hits++;
        return frames.Count == 0 ? null : frames[Math.Clamp(index, 0, frames.Count - 1)];
    }
    public LpmDocument? Menu(string source)
    {
        CheckLanguage();
        if (source.Length == 0 || !files.Exists(source)) return null;
        var key = GamePath.ParseReference(source).Path;
        if (!menus.TryGetValue(key, out var menu)) menus[key] = menu = LpmReader.Read(files.ReadAllBytes(source), encoding);
        return menu;
    }
    /// <summary>Control states are equal horizontal cells in one image, independent of GAL animation frames.</summary>
    public RgbaImage? StripImage(string source, int count, int index)
    {
        var image = Image(source);
        if (image is null || count < 1 || image.Width < count) return null;
        index = Math.Clamp(index, 0, count - 1);
        var cells = strips.GetOrCreateValue(image);
        if (!cells.TryGetValue((count, index), out var cell))
        {
            int width = image.Width / count; var pixels = new byte[checked(width * image.Height * 4)];
            for (int row = 0; row < image.Height; row++) image.Pixels.AsSpan((row * image.Width + index * width) * 4, width * 4).CopyTo(pixels.AsSpan(row * width * 4));
            cells[(count, index)] = cell = new(width, image.Height, pixels);
        }
        return cell;
    }
    public void Invalidate(string source) { images.Remove(GamePath.ParseReference(source).Path); menus.Remove(GamePath.ParseReference(source).Path); }
}
