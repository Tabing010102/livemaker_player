using System.Text;
using System.Security.Cryptography;
using System.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Media.Video;

namespace LiveMaker.Media;

/// <summary>Resolved VFS images. Budgets apply to complete animation sets and derived control strips.</summary>
public sealed class GameMediaCache
{
    public const long DefaultBudgetBytes = 128L * 1024 * 1024;
    private const int MaxRecentStills = 4;
    private const int MinRecentStillBytes = 8 * 1024 * 1024;
    private sealed class ImageSet
    {
        private readonly RgbaImage? single;
        private readonly GalDisplayFrames? gal;
        private readonly int[] delays;
        public ImageSet(RgbaImage image) : this(image, [0]) { }
        public ImageSet(RgbaImage image, int[] delays) => (single, this.delays) = (image, delays);
        public ImageSet(GalDisplayFrames frames, int[] delays) => (gal, this.delays) = (frames, delays);
        public RgbaImage? DecodedStill => single ?? gal?.DecodedStill;
        public RgbaImage Frame(int index) => gal?.GetFrame(index) ?? single!;
        public int FrameCount => gal is null ? 1 : delays.Length;
        public IReadOnlyList<int> Delays => delays;
        public long FrameBytes => gal?.ResidentBytes ?? single!.Pixels.Length;
        public Dictionary<(RgbaImage Image, int Count, int Index), RgbaImage> Strips { get; } = [];
        public IEnumerable<RgbaImage> All => (gal?.Decoded ?? [single!]).Concat(Strips.Values);
        public long Bytes => FrameBytes + Strips.Values.Sum(i => (long)i.Pixels.Length);
    }
    private static readonly RgbaImage missingImage = new(8, 8, new byte[8 * 8 * 4]);
    private readonly GameFileSystem files;
    private readonly Encoding encoding;
    private readonly BudgetCache<string, ImageSet> images;
    private readonly Dictionary<string, LpmDocument> menus = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> missing = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (GameFileVersion? Version, string? Hash)> revisions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ImageSet placeholder = new(missingImage);
    private readonly FfmpegBackend? ffmpeg;
    private GameFileSystem.ReadBatch? activeReads;
    private long translationRevision;
    private long mediaRevision;
    // A cut-in can return several times before the next Gen2. Keep no strong reference to
    // its LOH array (or its GL texture); collection always wins over a later cache miss.
    private sealed record RecentStill(string Key, GameFileVersion Version, int Width, int Height, WeakReference<byte[]> Pixels);
    private readonly List<RecentStill> recentStills = [];
    /// <summary>For playback hosts that treat cached pixels as read-only. An evicted, immutable
    /// archive still may reuse its uncollected RGBA buffer on the next load.</summary>
    public bool ReuseReadOnlyArchiveStills { get; init; }
    internal long TranslationRevision => files.TranslationRevision;
    public GameMediaCache(GameFileSystem files, Encoding encoding, long budgetBytes = DefaultBudgetBytes, CacheLifetime? lifetime = null, FfmpegBackend? ffmpeg = null)
    {
        this.files = files; this.encoding = encoding; this.ffmpeg = ffmpeg; translationRevision = files.TranslationRevision; mediaRevision = files.MediaRevision;
        images = new(budgetBytes, StringComparer.OrdinalIgnoreCase, lifetime);
        images.Removed = (key, set) =>
        {
            revisions.Remove(key, out var old);
            if (ReuseReadOnlyArchiveStills && old.Version is { Layer: GameFileLayer.Archive } archive &&
                set.DecodedStill is { Pixels.Length: >= MinRecentStillBytes } still)
            {
                if (recentStills.Count == MaxRecentStills) recentStills.RemoveAt(0);
                recentStills.Add(new(key, archive, still.Width, still.Height, new(still.Pixels)));
            }
            foreach (var image in set.All) ImageInvalidated?.Invoke(image);
        };
    }
    private void CheckLanguage()
    {
        if (translationRevision == files.TranslationRevision && mediaRevision == files.MediaRevision) return;
        images.Clear(); menus.Clear(); missing.Clear(); revisions.Clear(); recentStills.Clear(); translationRevision = files.TranslationRevision;
        mediaRevision = files.MediaRevision;
    }
    public Action<string>? Diagnostic { get; set; }
    /// <summary>Called on the owner thread, after submitted GL batches have finished.</summary>
    public Action<RgbaImage>? ImageInvalidated { get; set; }
    public int DecodedImages { get; private set; }
    public Action<MediaOperation>? Operation { get; set; }
    public CacheStatistics Statistics => images.Statistics;
    public bool NeedsTrim(bool recheckPins) => images.NeedsTrim(recheckPins);
    public long BudgetBytes { get => images.BudgetBytes; set => images.BudgetBytes = value; }

    public sealed class BuildReads : IDisposable
    {
        private readonly GameMediaCache owner;
        private readonly GameFileSystem.ReadBatch reads;
        private readonly bool ownsReads;
        private Dictionary<GameFileSystem, GameFileSystem.ReadBatch>? other;
        private bool disposed;
        internal BuildReads(GameMediaCache owner)
        {
            this.owner = owner;
            ownsReads = owner.activeReads is null;
            reads = owner.activeReads ??= owner.files.BeginReadBatch();
        }
        public GameFileSystem.ReadBatch? For(GameFileSystem? files)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (files is null) return null;
            if (ReferenceEquals(files, owner.files)) return reads;
            other ??= [];
            return other.TryGetValue(files, out var batch) ? batch : other[files] = files.BeginReadBatch();
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (other is not null) foreach (var batch in other.Values) batch.Dispose();
            if (ownsReads) { owner.activeReads = null; reads.Dispose(); }
        }
    }
    public BuildReads BeginBuild() => new(this);
    public RgbaImage? TransitionMask(string source)
    {
        var image = Image(source);
        return ReferenceEquals(image, missingImage) ? null : image;
    }
    public RgbaImage? Image(string source, int index = 0)
    {
        var set = Load(source);
        return set is null ? null : Frame(set, source, index);
    }
    public MediaFrameInfo? FrameInfo(string source)
    {
        var set = Load(source);
        if (set is null || ReferenceEquals(set, placeholder)) return null;
        var image = set.DecodedStill ?? set.Frame(0);
        return new(image.Width, image.Height, set.FrameCount, set.Delays);
    }
    public IReadOnlyList<int> FrameDurations(string source) => FrameInfo(source)?.DelaysMs ?? [0];
    private RgbaImage Frame(ImageSet set, string source, int index)
    {
        long size = set.FrameBytes, started = Operation is null ? 0 : Stopwatch.GetTimestamp();
        var frame = set.Frame(index);
        if (size != set.FrameBytes)
        {
            images.UpdateSize(GamePath.ParseReference(source).Path, set.Bytes);
            Operation?.Invoke(new("image-frame-decode", source, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        }
        return frame;
    }
    private ImageSet? Load(string source)
    {
        CheckLanguage();
        if (source.Length == 0 || source.StartsWith('$')) return null;
        var key = GamePath.ParseReference(source).Path;
        var resolved = activeReads is { } batch ? batch.Resolve(source) : files.Resolve(source);
        var version = resolved is null ? null : activeReads is { } read ? read.VersionOf(resolved) : files.VersionOf(resolved);
        ReadOnlyMemory<byte>? current = null; string? hash = null;
        // Legacy callback mounts and external physical save: files have no owned revision.
        // Keep content detection there, including same-size edits with a preserved timestamp.
        if (resolved is not null && !resolved.IsFrameSequence && version is not { CompareContent: false })
        { current = files.ReadView(resolved); hash = Convert.ToHexString(SHA256.HashData(current.Value.Span)); }
        if (revisions.TryGetValue(key, out var old) && (resolved is null || old != (version, hash))) images.Remove(key);
        if (!images.TryGet(key, out var set))
        {
            if (resolved is null) { if (missing.Add(source)) Diagnostic?.Invoke(source); return placeholder; }
            missing.Remove(source);
            long started = Stopwatch.GetTimestamp();
            var reused = ReuseStill(key, version);
            if (reused is not null) set = new(reused);
            else
            {
                if (resolved.IsFrameSequence)
                {
                    var sequence = files.ReadFrameSequence(resolved);
                    var frames = sequence.Frames.Select(frame => StandardImageCodec.Decode(File.ReadAllBytes(FrameSequenceFormat.FramePath(resolved.PhysicalPath!, frame)))).ToArray();
                    set = new(new GalDisplayFrames(frames), sequence.Frames.Select(f => Math.Max(1, f.DelayMs)).ToArray());
                }
                else
                {
                    var data = current ?? files.ReadView(resolved);
                    if (data.Span.StartsWith("LiveCinema"u8) || data.Span.StartsWith("LiveMotion"u8)) return null;
                    if (data.Span.StartsWith("Gale"u8))
                    {
                        var metadata = GalDecoder.ReadMetadata(data, encoding);
                        set = new(GalDecoder.OpenForDisplay(data, encoding), metadata.Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray());
                    }
                    else
                    {
                        set = DecodeStandardOrFfmpeg(data, resolved.Path);
                    }
                }
                DecodedImages++;
            }
            images.Set(key, set, set.Bytes);
            revisions[key] = (version, hash);
            Operation?.Invoke(new(reused is null ? "image-decode" : "image-reuse", source, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        }
        return set;
    }

    private ImageSet DecodeStandardOrFfmpeg(ReadOnlyMemory<byte> data, string path)
    {
        string extension = System.IO.Path.GetExtension(path);
        if (ffmpeg is not null && (extension.Equals(".gif", StringComparison.OrdinalIgnoreCase) || extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".tif", StringComparison.OrdinalIgnoreCase) || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase) || extension.Equals(".apng", StringComparison.OrdinalIgnoreCase)))
            if (FfmpegImageDecoder.TryDecode(ffmpeg!, data, out var frames, out var delays)) return new(new GalDisplayFrames(frames), delays);
        try { return new(StandardImageCodec.Decode(data)); }
        catch (InvalidDataException) when (ffmpeg is not null && FfmpegImageDecoder.TryDecode(ffmpeg, data, out var frames, out var delays))
        { return new(new GalDisplayFrames(frames), delays); }
    }
    private RgbaImage? ReuseStill(string key, GameFileVersion? version)
    {
        for (int i = 0; i < recentStills.Count; i++)
        {
            var still = recentStills[i];
            if (!StringComparer.OrdinalIgnoreCase.Equals(still.Key, key)) continue;
            recentStills.RemoveAt(i);
            if (still.Version == version && still.Pixels.TryGetTarget(out var pixels)) return new(still.Width, still.Height, pixels);
            break;
        }
        return null;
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
        var set = Load(source);
        if (set is null || count < 1) return null;
        var image = Frame(set, source, 0);
        if (image.Width < count) return null;
        index = Math.Clamp(index, 0, count - 1);
        if (!set.Strips.TryGetValue((image, count, index), out var cell))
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
    public void Invalidate(string source)
    {
        string key = GamePath.ParseReference(source).Path;
        images.Remove(key); menus.Remove(key); recentStills.Clear();
    }
}
