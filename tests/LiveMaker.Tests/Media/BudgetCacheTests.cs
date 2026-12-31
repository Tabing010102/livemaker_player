using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Vm;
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
    public void PlayerOwnedSnapshotsTrackOverwritesRemovalsRestoresAndMountReplacement()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("versioned-images"));
        var store = new VmSaveStore(new()); store.Mount(files);
        var cache = new GameMediaCache(files, LmEncoding.Cp932); var retired = new List<RgbaImage>(); cache.ImageInvalidated = retired.Add;
        static byte[] Gal(byte red) => GalEncoder.Encode(new(2, 1, [red, 0, 0, 255, 0, 0, 0, 255]));
        foreach (var prefix in new[] { "mem:", "save:" })
        {
            var path = prefix + "pic.gal"; var first = Gal(11); files.WriteAllBytes(path, first);
            var resolved = files.Resolve(path)!; var snapshot = files.ReadView(resolved);
            Assert.Equal(snapshot, files.ReadView(files.Resolve(path)!)); // same backing storage, no payload copy on lookup
            var old = cache.Image(path); var strip = cache.StripImage(path, 2, 0); Assert.Equal(11, old!.Pixels[0]);
            Assert.Same(old, cache.Image(path.ToUpperInvariant()));
            byte[] copy = files.ReadAllBytes(resolved); copy[0] = 0; Assert.Equal(first, snapshot.ToArray());
            files.WriteAllBytes(path, Gal(12)); Assert.NotEqual(files.VersionOf(resolved), files.VersionOf(files.Resolve(path)!));
            Assert.Equal(12, cache.Image(path)!.Pixels[0]); Assert.Contains(old, retired); Assert.Contains(strip!, retired);
            Assert.Equal(first, files.ReadView(resolved).ToArray());
            if (prefix == "mem:")
            {
                var saved = files.CaptureMemory(); Assert.True(files.RemoveMemoryFile(path)); Assert.Null(cache.TransitionMask(path));
                files.RestoreMemory(saved); Assert.Equal(12, cache.Image(path)!.Pixels[0]);
            }
            else
            {
                store.Remove(path); Assert.Null(cache.TransitionMask(path)); files.WriteAllBytes("save:pic.png", Gal(14));
                Assert.Equal(14, cache.Image(path)!.Pixels[0]); files.WriteAllBytes(path, Gal(15)); Assert.Equal(15, cache.Image(path)!.Pixels[0]);
                var before = cache.Image(path); store.Mount(files); Assert.NotSame(before, cache.Image(path)); // identical entry, new mount
                var replacement = new VmSaveStore(new()); replacement.Mount(files); Assert.Null(cache.TransitionMask(path));
                files.WriteAllBytes(path, Gal(16)); Assert.Equal(16, cache.Image(path)!.Pixels[0]);
                // Legacy format-edit access stays writable, but cannot change a previously issued snapshot.
                var fixedView = files.ReadView(files.Resolve(path)!); replacement.Find(path)!.Data[0] = 0;
                Assert.Equal((byte)'G', fixedView.Span[0]); Assert.Equal(0, files.ReadView(files.Resolve(path)!).Span[0]);
            }
        }
        const string original = "ui.gal"; files.SetTranslationOverride(original, Gal(20)); Assert.Equal(20, cache.Image(original)!.Pixels[0]);
        files.SetTranslationOverride(original, Gal(21)); Assert.Equal(21, cache.Image(original)!.Pixels[0]);
        files.SetLanguage(null); Assert.Null(cache.TransitionMask(original));
    }

    [Fact]
    public void ExternalSaveImagesStillDetectSameLengthTimestampPreservingEdits()
    {
        var root = TestArtifacts.DirectoryFor("physical-save-image-" + Guid.NewGuid().ToString("N"));
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName, save = Path.Combine(root, "saves");
        using var files = GameFileSystem.Open(game, saveDirectory: save); var cache = new GameMediaCache(files, LmEncoding.Cp932);
        byte[] image = [.. "BM"u8, 58,0,0,0, 0,0,0,0, 54,0,0,0, 40,0,0,0, 1,0,0,0, 1,0,0,0, 1,0, 24,0, .. new byte[24], 0,0,1,0];
        files.WriteAllBytes("save:p.bmp", image); const string reference = "save:p.gal";
        var first = cache.Image(reference); Assert.Equal(1, first!.Pixels[0]); Assert.Same(first, cache.Image(reference));
        var path = Path.Combine(save, "p.bmp"); var stamp = File.GetLastWriteTimeUtc(path); image[^2] = 2; File.WriteAllBytes(path, image); File.SetLastWriteTimeUtc(path, stamp);
        Assert.Equal(2, cache.Image(reference)!.Pixels[0]); File.Delete(path); Assert.Null(cache.TransitionMask(reference));
    }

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
    public void IdleTimeFollowsHitsInsertionsAndFirstUnpinnedCensusWithoutChangingPressureLru()
    {
        var time = new CacheLifetime { FrameMilliseconds = 0, IdleSeconds = 5 };
        var cache = new BudgetCache<string, int>(100, lifetime: time);
        List<string> retired = []; cache.Removed = (key, _) => retired.Add(key);
        cache.Set("cold", 1, 4); cache.Set("warm", 2, 4); cache.Set("held", 3, 8); cache.Trim((k, _) => k == "held");
        time.FrameMilliseconds = 4000; Assert.True(cache.TryGet("warm", out _)); cache.Set("new", 4, 4);
        time.FrameMilliseconds = 5000; cache.Trim((k, _) => k == "held"); Assert.Equal(["cold"], retired);
        Assert.Equal((16L, 8L, 1L), (cache.Statistics.Bytes, cache.Statistics.PinnedBytes, cache.Statistics.Evictions));
        time.FrameMilliseconds = 90_000; cache.Trim((k, _) => k == "held"); Assert.Equal(["cold", "warm", "new"], retired);
        time.FrameMilliseconds = 190_000; cache.Trim(); Assert.Equal(8, cache.Statistics.Bytes); // Held until this census, not stale at release.
        time.FrameMilliseconds += 4999; cache.Trim(); Assert.Equal(8, cache.Statistics.Bytes);
        time.FrameMilliseconds++; cache.Trim(); Assert.Equal(4, cache.Statistics.Evictions); Assert.Equal(0, cache.Count);
        time.IdleSeconds = 0; cache.Set("off", 5, 128); cache.Trim((_, _) => true);
        time.FrameMilliseconds += 9_000_000; cache.Trim((_, _) => true);
        Assert.Equal(128, cache.Statistics.PinnedBytes); Assert.False(cache.NeedsTrim(false));
        cache.BudgetBytes = 128; cache.Trim(); time.FrameMilliseconds += 9_000_000; cache.Trim(); Assert.Equal(1, cache.Count);
        cache.BudgetBytes = 0; cache.Trim(); Assert.Equal(5, cache.Statistics.Evictions);
    }

    [Fact]
    public void SteadyHitsAndIdleCensusesAllocateNoManagedBytes()
    {
        var clock = new CacheLifetime { FrameMilliseconds = 0 };
        var cache = new BudgetCache<string, int>(1, lifetime: clock);
        Func<string, int, bool> pin = static (_, _) => true;
        cache.Set("scene", 1, 2); cache.TryGet("scene", out _); cache.Trim(pin);
        long before = GC.GetAllocatedBytesForCurrentThread(); bool missed = false, unnecessary = false;
        for (int i = 1; i <= 3600; i++)
        {
            clock.FrameMilliseconds = i * 16L;
            missed |= !cache.TryGet("scene", out _); unnecessary |= cache.NeedsTrim(false);
            if (i % 60 == 0) cache.Trim(pin);
        }
        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta); Assert.False(missed); Assert.False(unnecessary);
    }

    [Fact]
    public void IdleAudioProtectsSharedLoadedAndPausedClipsThenExpiresFromLastTrackRelease()
    {
        var time = new CacheLifetime { FrameMilliseconds = 0, IdleSeconds = 5 };
        using var host = new MixerAudioHost(new AudioMixer(4), lifetime: time);
        byte[] a = Wave([0, .25f, .5f, .75f]), b = Wave([1, 1, 1, 1]);
        host.Load("paused", "a.wav", a, 0); host.Play("paused", true, 0); host.SetPaused("paused", true, 0);
        host.Load("mirror", "a.wav", a, 0); host.Load("loaded", "b.wav", b, 0);
        time.FrameMilliseconds = 50_000; host.TrimIdle(); host.Stop("mirror");
        Assert.Equal((2, 32L), (host.Statistics.Entries, host.Statistics.PinnedBytes)); Assert.True(host.GetPlayback("paused").Paused);
        host.Stop("paused"); Assert.Equal((2, 16L), (host.Statistics.Entries, host.Statistics.PinnedBytes));
        time.FrameMilliseconds += 4999; host.TrimIdle(); Assert.Equal(2, host.Statistics.Entries);
        time.FrameMilliseconds++; host.TrimIdle(); Assert.Equal((1, 1L, 16L), (host.Statistics.Entries, host.Statistics.Evictions, host.Statistics.PinnedBytes));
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
    public void FontIndexRoundTripsAllFaceMetadataWithCamelCaseKeys()
    {
        var face = new FontFaceInfo(3, 256, ["Example", "示例"], true, true)
        {
            FamilyNames = [new(0x409, 1, "Example"), new(0x804, 16, "示例")],
            Weight = 700, Symbol = true, Coverage = FontCoverage.Latin | FontCoverage.Han
        };
        var index = new FontIndex(1, new() { ["Example.ttc"] = new(4096, 123, [face]) });
        var json = JsonSerializer.SerializeToUtf8Bytes(index, FontIndexJsonContext.Default.FontIndex);
        var entry = JsonNode.Parse(json)!["files"]!["Example.ttc"]!;
        Assert.Equal(123L, (long)entry["lastWriteTicks"]!);
        Assert.Equal(16, (int)entry["faces"]![0]!["familyNames"]![1]!["nameId"]!);
        var restored = JsonSerializer.Deserialize(json, FontIndexJsonContext.Default.FontIndex)!;
        var actual = Assert.Single(restored.Files["Example.ttc"].Faces);
        Assert.Equal(face.Names, actual.Names);
        Assert.Equal(face.FamilyNames, actual.FamilyNames);
        Assert.Equal((face.Index, face.Offset, face.Bold, face.Italic, face.Weight, face.Symbol, face.Coverage),
            (actual.Index, actual.Offset, actual.Bold, actual.Italic, actual.Weight, actual.Symbol, actual.Coverage));
    }

    [Fact]
    public void FontIndexValidatesFileMetadataAndRecoversFromDamagedCache()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows font fixture test.");
        string root = TestArtifacts.DirectoryFor("perf-font-index");
        string file = Path.Combine(root, "font.ttc"), index = Path.Combine(root, "cache", "fonts.json");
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
        string cacheDirectory = Path.GetDirectoryName(index)!;
        if (Directory.Exists(cacheDirectory))
        {
            File.Delete(index);
            Directory.Delete(cacheDirectory);
        }
        Assert.False(Directory.Exists(cacheDirectory));
        var first = SystemFontCatalog.ScanDirectories([root], index);
        Assert.True(File.Exists(index));
        var second = SystemFontCatalog.ScanDirectories([root], index);
        Assert.Equal(1, first.FilesRead); Assert.Equal(1, second.CacheHits); Assert.Equal(0, second.FilesRead);
        Assert.Equal(first.Find("MS Gothic")!.Face.Index, second.Find("ＭＳ ゴシック")!.Face.Index);
        var json = JsonNode.Parse(File.ReadAllBytes(index))!;
        Assert.Equal(1, (int)json["version"]!);
        Assert.NotNull(json["files"]![file]!["faces"]);
        json["version"] = 2;
        File.WriteAllText(index, json.ToJsonString());
        var rebuilt = SystemFontCatalog.ScanDirectories([root], index);
        Assert.Equal(1, rebuilt.FilesRead); Assert.Equal(0, rebuilt.CacheHits);
        Assert.Equal(1, (int)JsonNode.Parse(File.ReadAllBytes(index))!["version"]!);
        Assert.Equal(1, SystemFontCatalog.ScanDirectories([root], index).CacheHits);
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
