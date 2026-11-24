using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Media;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Media.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Media;

public sealed class BudgetCacheTests
{
    [Fact]
    public void SameSizeReplacementAndDerivedGrowthRearmPressureChecksButHitsDoNot()
    {
        var cache = new BudgetCache<string, string>(0);
        cache.Set("a", "held", 10); cache.Trim((_, _) => true);
        Assert.True(cache.TryGet("a", out _)); Assert.False(cache.NeedsTrim(false));
        cache.UpdateSize("a", 10); Assert.False(cache.NeedsTrim(false));
        cache.UpdateSize("a", 14); Assert.True(cache.NeedsTrim(false)); cache.Trim((_, _) => true);
        cache.Set("a", "unreferenced", 14); Assert.True(cache.NeedsTrim(false)); cache.Trim();
        Assert.Equal(0, cache.Statistics.Bytes);
        cache.BudgetBytes = 16; cache.Set("b", "warm", 8); cache.Trim(); Assert.False(cache.NeedsTrim(true));
        cache.BudgetBytes = 4; Assert.True(cache.NeedsTrim(false));
    }

    [Fact]
    public void LruProtectsReferencedEntriesAndReclaimsOversizeEntryAfterRelease()
    {
        var removed = new List<string>();
        var cache = new BudgetCache<string, string>(10) { Removed = (key, _) => removed.Add(key) };
        cache.Set("a", "a", 4); cache.Set("b", "b", 4); cache.Set("c", "c", 4);
        Assert.True(cache.TryGet("a", out _));
        cache.Trim(); Assert.Equal(["b"], removed);
        cache.Set("active", "active", 20); cache.Trim((key, _) => key == "active");
        Assert.Equal(20, cache.Statistics.Bytes); Assert.Equal(20, cache.Statistics.PinnedBytes);
        Assert.Equal(3, cache.Statistics.Evictions);
        cache.Trim(); Assert.Equal(0, cache.Statistics.Bytes); Assert.Equal(4, cache.Statistics.Evictions);
    }

    [Fact]
    public void ImageBudgetIncludesStripsAndPinsInvisibleSceneSourcesOrRetainedLayouts()
    {
        string root = TestArtifacts.DirectoryFor("perf-images");
        using (var file = File.Create(Path.Combine(root, "a.png"))) StandardImageCodec.WritePng(new(4, 2, new byte[32]), file);
        using (var file = File.Create(Path.Combine(root, "b.png"))) StandardImageCodec.WritePng(new(4, 2, new byte[32]), file);
        using var files = GameFileSystem.Open(root);
        var released = new List<RgbaImage>();
        var cache = new GameMediaCache(files, LmEncoding.Cp932, 1) { ImageInvalidated = released.Add };
        var a = cache.Image("a.png")!; var strip = cache.StripImage("a.png", 2, 1)!; var b = cache.Image("b.png")!;
        cache.Trim(new HashSet<string>(["a.png"], StringComparer.OrdinalIgnoreCase), new HashSet<RgbaImage>([b], ReferenceEqualityComparer.Instance));
        Assert.Empty(released); Assert.Equal(80, cache.Statistics.Bytes); Assert.Equal(80, cache.Statistics.PinnedBytes);
        cache.Trim(new HashSet<string>(), new HashSet<RgbaImage>());
        Assert.Equal(0, cache.Statistics.Bytes); Assert.Contains(a, released); Assert.Contains(strip, released); Assert.Contains(b, released);
        Assert.NotSame(a, cache.Image("a.png"));
    }

    [Fact]
    public void AudioBudgetKeepsLoadedPausedAndStoppedTimelineUntilObjectRelease()
    {
        var mixer = new AudioMixer(4);
        var host = new MixerAudioHost(mixer, budgetBytes: 1);
        byte[] a = Wave([0, .25f, .5f, .75f]), b = Wave([1, 1, 1, 1]);
        host.Load("a", "a.wav", a, 0); host.Play("a", true, 0); host.SetRepeat("a", true, 500);
        host.Load("b", "b.wav", b, 0);
        Assert.Equal(32, host.Statistics.PinnedBytes); Assert.Equal(32, host.Statistics.Bytes);
        var buffer = new float[12]; mixer.Render(buffer);
        Assert.Equal(new float[] { 0, 0, .25f, .25f, .5f, .5f, .75f, .75f, .5f, .5f, .75f, .75f }, buffer);
        Assert.Equal(500, host.GetPlayback("a").PositionMs);
        host.SetPaused("a", true, 1500); host.Trim(); Assert.Equal(2, host.Statistics.Entries);
        host.Stop("b"); Assert.Equal(16, host.Statistics.Bytes);
        host.Load("copy", "a.wav", a, 1500); Assert.Equal(1, host.Statistics.Hits);
        host.Stop("a"); Assert.Equal(16, host.Statistics.Bytes);
        host.Stop("copy"); Assert.Equal(0, host.Statistics.Bytes);
    }

    [Fact]
    public void FontIndexValidatesFileMetadataAndRecoversFromDamagedCache()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows font fixture test.");
        string root = TestArtifacts.DirectoryFor("perf-font-index");
        string file = Path.Combine(root, "font.ttc"), index = Path.Combine(root, "index.json");
        File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msgothic.ttc"), file, true);
        using (var stream = File.OpenRead(file))
        {
            var original = TtcSplitter.Faces(File.ReadAllBytes(file)); var indexed = TtcSplitter.Faces(stream);
            Assert.Equal(original.Count, indexed.Count);
            for (int i = 0; i < original.Count; i++)
            {
                Assert.Equal(original[i].Names, indexed[i].Names); Assert.Equal(original[i].Offset, indexed[i].Offset);
                Assert.Equal(original[i].Bold, indexed[i].Bold); Assert.Equal(original[i].Italic, indexed[i].Italic);
            }
        }
        File.Delete(index);
        var first = SystemFontCatalog.ScanDirectories([root], index);
        var second = SystemFontCatalog.ScanDirectories([root], index);
        Assert.Equal(1, first.FilesRead); Assert.Equal(1, second.CacheHits); Assert.Equal(0, second.FilesRead);
        Assert.Equal(first.Find("MS Gothic")!.Face.Index, second.Find("ＭＳ ゴシック")!.Face.Index);
        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddSeconds(1));
        Assert.Equal(1, SystemFontCatalog.ScanDirectories([root], index).FilesRead);
        File.WriteAllText(index, "broken"); Assert.Equal(1, SystemFontCatalog.ScanDirectories([root], index).FilesRead);
        File.Delete(file); Assert.Empty(SystemFontCatalog.ScanDirectories([root], index).Faces);
    }

    private static byte[] Wave(float[] samples)
    {
        using var memory = new MemoryStream(); using var writer = new BinaryWriter(memory);
        writer.Write("RIFF"u8); writer.Write(36 + samples.Length * 4); writer.Write("WAVEfmt "u8); writer.Write(16);
        writer.Write((short)3); writer.Write((short)1); writer.Write(4); writer.Write(16); writer.Write((short)4); writer.Write((short)32);
        writer.Write("data"u8); writer.Write(samples.Length * 4); foreach (float sample in samples) writer.Write(sample);
        return memory.ToArray();
    }
}
