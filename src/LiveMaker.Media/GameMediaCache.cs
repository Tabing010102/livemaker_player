using System.Text;
using System.Security.Cryptography;
using System.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Diagnostics;

namespace LiveMaker.Media;

/// <summary>Resolved VFS images. Budgets apply to complete animation sets and derived control strips.</summary>
public sealed class GameMediaCache
{
    public const long DefaultBudgetBytes = 256L * 1024 * 1024;
    private sealed class ImageSet(IReadOnlyList<RgbaImage> frames)
    {
        public IReadOnlyList<RgbaImage> Frames { get; } = frames;
        public Dictionary<(RgbaImage Image, int Count, int Index), RgbaImage> Strips { get; } = [];
        public IEnumerable<RgbaImage> All => Frames.Concat(Strips.Values);
        public long Bytes => All.Sum(i => (long)i.Pixels.Length);
    }
    private static readonly RgbaImage missingImage = new(8, 8, new byte[8 * 8 * 4]);
    private readonly GameFileSystem files;
    private readonly Encoding encoding;
    private readonly BudgetCache<string, ImageSet> images;
    private readonly Dictionary<string, LpmDocument> menus = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> missing = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> revisions = new(StringComparer.OrdinalIgnoreCase);
    private long translationRevision;
    internal long TranslationRevision => files.TranslationRevision;
    public GameMediaCache(GameFileSystem files, Encoding encoding, long budgetBytes = DefaultBudgetBytes)
    {
        this.files = files; this.encoding = encoding; translationRevision = files.TranslationRevision;
        images = new(budgetBytes, StringComparer.OrdinalIgnoreCase);
        images.Removed = (key, set) => { revisions.Remove(key); foreach (var image in set.All) ImageInvalidated?.Invoke(image); };
    }
    private void CheckLanguage()
    {
        if (translationRevision == files.TranslationRevision) return;
        images.Clear(); menus.Clear(); missing.Clear(); revisions.Clear(); translationRevision = files.TranslationRevision;
    }
    public Action<string>? Diagnostic { get; set; }
    /// <summary>Called on the owner thread, after submitted GL batches have finished.</summary>
    public Action<RgbaImage>? ImageInvalidated { get; set; }
    public int DecodedImages { get; private set; }
    public Action<MediaOperation>? Operation { get; set; }
    public CacheStatistics Statistics => images.Statistics;
    public bool NeedsTrim(bool recheckPins) => images.NeedsTrim(recheckPins);
    public long BudgetBytes { get => images.BudgetBytes; set => images.BudgetBytes = value; }
    public RgbaImage? TransitionMask(string source)
    {
        var image = Image(source);
        return ReferenceEquals(image, missingImage) ? null : image;
    }
    public RgbaImage? Image(string source, int index = 0)
    {
        var set = Load(source);
        return set is null || set.Frames.Count == 0 ? null : set.Frames[Math.Clamp(index, 0, set.Frames.Count - 1)];
    }
    private ImageSet? Load(string source)
    {
        CheckLanguage();
        if (source.Length == 0 || source.StartsWith('$')) return null;
        var key = GamePath.ParseReference(source).Path;
        byte[]? current = null;
        string? hash = null;
        if (source.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || source.StartsWith("save:", StringComparison.OrdinalIgnoreCase))
        {
            if (!files.Exists(source)) { images.Remove(key); if (missing.Add(source)) Diagnostic?.Invoke(source); return new([missingImage]); }
            missing.Remove(source); current = files.ReadAllBytes(source); hash = Convert.ToHexString(SHA256.HashData(current));
            if (revisions.GetValueOrDefault(key) != hash) images.Remove(key);
        }
        if (!images.TryGet(key, out var set))
        {
            if (!files.Exists(source)) { if (missing.Add(source)) Diagnostic?.Invoke(source); return new([missingImage]); }
            long started = Stopwatch.GetTimestamp();
            var data = current ?? files.ReadAllBytes(source);
            if (data.AsSpan().StartsWith("LiveCinema"u8) || data.AsSpan().StartsWith("LiveMotion"u8)) return null;
            set = new(data.AsSpan().StartsWith("Gale"u8)
                ? GalDecoder.Decode(data, encoding).Frames.Select(f => f.Composite).ToArray()
                : [StandardImageCodec.Decode(data)]);
            images.Set(key, set, set.Bytes); DecodedImages++;
            if (hash is not null) revisions[key] = hash;
            Operation?.Invoke(new("image-decode", source, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        }
        return set;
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
        var set = Load(source); var image = set?.Frames.FirstOrDefault();
        if (image is null || count < 1 || image.Width < count) return null;
        index = Math.Clamp(index, 0, count - 1);
        if (!set!.Strips.TryGetValue((image, count, index), out var cell))
        {
            int width = image.Width / count; var pixels = new byte[checked(width * image.Height * 4)];
            for (int row = 0; row < image.Height; row++) image.Pixels.AsSpan((row * image.Width + index * width) * 4, width * 4).CopyTo(pixels.AsSpan(row * width * 4));
            set.Strips[(image, count, index)] = cell = new(width, image.Height, pixels);
            images.UpdateSize(GamePath.ParseReference(source).Path, set.Bytes);
        }
        return cell;
    }
    /// <summary>Protect both explicit source references and retained layouts/transition images, including hidden objects.</summary>
    public void Trim(IReadOnlySet<string> sources, IReadOnlySet<RgbaImage> retained)
        => images.Trim((key, set) => sources.Contains(key) || set.All.Any(retained.Contains));
    public IEnumerable<RgbaImage> ReferencedImages(IReadOnlySet<string> sources)
        => images.Entries.Where(p => sources.Contains(p.Key)).SelectMany(p => p.Value.All);
    public void Invalidate(string source) { images.Remove(GamePath.ParseReference(source).Path); menus.Remove(GamePath.ParseReference(source).Path); }
}
