using System.Text;
using System.Security.Cryptography;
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
    public Action<string>? Diagnostic { get; set; }
    public int DecodedImages { get; private set; }
    public RgbaImage? TransitionMask(string source)
    {
        var image = Image(source);
        return ReferenceEquals(image, missingImage) ? null : image;
    }
    public RgbaImage? Image(string source, int index = 0)
    {
        if (source.Length == 0 || source.StartsWith('$')) return null;
        var key = GamePath.ParseReference(source).Path;
        byte[]? current = null;
        if (source.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || source.StartsWith("save:", StringComparison.OrdinalIgnoreCase))
        {
            if (!files.Exists(source)) { images.Remove(key); if (missing.Add(source)) Diagnostic?.Invoke(source); return missingImage; }
            current = files.ReadAllBytes(source);
            var hash = Convert.ToHexString(SHA256.HashData(current));
            if (revisions.GetValueOrDefault(key) != hash) { images.Remove(key); revisions[key] = hash; }
        }
        if (!images.TryGetValue(key, out var frames))
        {
            if (!files.Exists(source)) { if (missing.Add(source)) Diagnostic?.Invoke(source); return missingImage; }
            var data = current ?? files.ReadAllBytes(source);
            if (data.AsSpan().StartsWith("LiveCinema"u8) || data.AsSpan().StartsWith("LiveMotion"u8)) return null;
            frames = data.AsSpan().StartsWith("Gale"u8)
                ? GalDecoder.Decode(data, encoding).Frames.Select(f => f.Composite).ToArray()
                : [StandardImageCodec.Decode(data)];
            images[key] = frames; DecodedImages++;
        }
        return frames.Count == 0 ? null : frames[Math.Clamp(index, 0, frames.Count - 1)];
    }
    public LpmDocument? Menu(string source)
    {
        if (source.Length == 0 || !files.Exists(source)) return null;
        var key = GamePath.ParseReference(source).Path;
        if (!menus.TryGetValue(key, out var menu)) menus[key] = menu = LpmReader.Read(files.ReadAllBytes(source), encoding);
        return menu;
    }
    public void Invalidate(string source) { images.Remove(GamePath.ParseReference(source).Path); menus.Remove(GamePath.ParseReference(source).Path); }
}
