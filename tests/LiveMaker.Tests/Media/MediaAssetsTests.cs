using System.Text;
using System.Text.Json;
using LiveMaker.Cli;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Media.Video;
using LiveMaker.Tests.TestSupport;
using LiveMaker.Tests.Archive;

namespace LiveMaker.Tests.Media;

public sealed class MediaAssetsTests
{
    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"version":2}""")]
    [InlineData("""{"version":1.0}""")]
    [InlineData("""{"version":"1"}""")]
    [InlineData("""{"version":true}""")]
    [InlineData("""{"version":null}""")]
    public void MediaManifestRequiresIntegerVersionOne(string json)
    {
        using var temp = new ArchiveTemporaryDirectory();
        string path = temp.File("assets.json");
        File.WriteAllText(path, json);
        var error = Assert.Throws<InvalidDataException>(() => MediaOverrideManifest.Read(path));
        Assert.Equal("Unsupported media override manifest version.", error.Message);
    }

    [Fact]
    public void AssetPacksWinInDeclaredOrderAndResolveOriginalSeparately()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        File.WriteAllBytes(Path.Combine(game, "sprite.gal"), [1]);
        string translation = Directory.CreateDirectory(Path.Combine(game, "translations", "zh", "files")).FullName;
        File.WriteAllBytes(Path.Combine(translation, "sprite.png"), [2]);
        string pack1 = MakePack(temp.File("pack-one"), "one"), pack2 = MakePack(temp.File("pack-two"), "two");
        using var files = GameFileSystem.Open(game, language: "zh");
        files.MountAssetPack(pack1); files.MountAssetPack(pack2);
        Assert.Equal(GameFileLayer.AssetPack, files.Resolve("sprite.gal")!.Layer);
        Assert.Equal("one", Encoding.UTF8.GetString(files.ReadAllBytes("sprite.gal")));
        Assert.Equal(GameFileLayer.Loose, files.ResolveOriginal("sprite.gal")!.Layer);
        files.UnmountAssetPack(files.AssetPacks[0].Id);
        Assert.Equal("two", Encoding.UTF8.GetString(files.ReadAllBytes("sprite.gal")));
        files.UnmountAssetPack(files.AssetPacks[0].Id);
        Assert.Equal(GameFileLayer.Translation, files.Resolve("sprite.gal")!.Layer);
        Assert.Equal(MediaFitMode.Contain, files.GetMediaFit("sprite.gal"));
    }

    [Fact]
    public void FrameSequenceIsIndexedAndKeepsExactDelays()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        File.Copy(TestResources.FixturePath("render", "pic.gal"), Path.Combine(game, "anim.gal"));
        string pack = Directory.CreateDirectory(temp.File("pack")).FullName;
        string frames = Directory.CreateDirectory(Path.Combine(pack, "files", "anim.gal.frames")).FullName;
        using (var output = File.Create(Path.Combine(frames, "0000.png"))) StandardImageCodec.WritePng(new(16, 8, new byte[16 * 8 * 4]), output);
        MediaCommandSupportForTest.WriteSequence(frames, "anim.gal", 16, 8, [("0000.png", 237)]);
        using var files = GameFileSystem.Open(game); files.MountAssetPack(pack);
        var resolved = files.Resolve("anim.gal")!;
        Assert.True(resolved.IsFrameSequence);
        var sequence = files.ReadFrameSequence(resolved);
        Assert.Equal(237, sequence.Frames.Single().DelayMs);
        var cache = new GameMediaCache(files, LmEncoding.Cp932);
        Assert.Equal((16, 8), (cache.Image("anim.gal")!.Width, cache.Image("anim.gal")!.Height));
        Assert.Equal(237, cache.FrameInfo("anim.gal")!.DelaysMs.Single());

        using var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        var image = vm.Scene.Create("image", SceneObjectKind.Image);
        vm.SetProperty(image.Name, PropertyType.PR_SOURCE, "anim.gal");
        Assert.Equal(1, vm.GetProperty(image.Name, PropertyType.PR_COUNT).AsInt());
    }

    [Fact]
    public void MediaSourcesCanBeLoadedTogetherWithoutCallingImageDecoderForNonImages()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        File.Copy(TestResources.FixturePath("se.wav"), Path.Combine(game, "sound.wav"));
        File.WriteAllBytes(Path.Combine(game, "movie.mp4"), [1, 2, 3]);
        File.Copy(TestResources.FixturePath("render", "pic.gal"), Path.Combine(game, "frame.gal"));
        string pack = Directory.CreateDirectory(temp.File("pack")).FullName;
        string frames = Directory.CreateDirectory(Path.Combine(pack, "files", "frame.gal.frames")).FullName;
        using (var output = File.Create(Path.Combine(frames, "0000.png"))) StandardImageCodec.WritePng(new(16, 8, new byte[16 * 8 * 4]), output);
        WriteSequence(frames, "frame.gal", [25]);
        File.WriteAllText(Path.Combine(pack, "assets.json"), """{"version":1}""");
        using var files = GameFileSystem.Open(game);
        files.MountAssetPack(pack);
        files.WriteAllBytes("mem:menu.lpm", "<PrevMenu><Button><Item><Name>item</Name></Item></Button></PrevMenu>"u8);
        var cache = new GameMediaCache(files, LmEncoding.Cp932);
        using var vm = new LmVm(new MemoryScriptSource(), video: new NullVideoHost()) { Files = files };
        vm.MediaFrameInfoProvider = source => cache.FrameInfo(source);
        var sound = vm.Scene.Create("sound", SceneObjectKind.Sound);
        var movie = vm.Scene.Create("movie", SceneObjectKind.Movie);
        var preview = vm.Scene.Create("preview", SceneObjectKind.PreviewMenu);
        var image = vm.Scene.Create("image", SceneObjectKind.Image);
        vm.SetProperty(sound.Name, PropertyType.PR_SOURCE, "sound.wav");
        vm.SetProperty(movie.Name, PropertyType.PR_SOURCE, "movie.mp4");
        vm.SetProperty(preview.Name, PropertyType.PR_SOURCE, "mem:menu.lpm");
        vm.SetProperty(image.Name, PropertyType.PR_SOURCE, "frame.gal");
        Assert.NotNull(preview.PreviewMenu);
        Assert.Equal(1, vm.GetProperty(image.Name, PropertyType.PR_COUNT).AsInt());
    }

    [Fact]
    public void MediaRevisionClearsVmFrameDurationCache()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        File.Copy(TestResources.FixturePath("render", "pic.gal"), Path.Combine(game, "anim.gal"));
        string pack = MakeFramePack(temp.File("pack"), "anim.gal", [10, 20]);
        using var files = GameFileSystem.Open(game); files.MountAssetPack(pack);
        var cache = new GameMediaCache(files, LmEncoding.Cp932);
        using var vm = new LmVm(new MemoryScriptSource()) { Files = files, MediaFrameInfoProvider = cache.FrameInfo };
        Assert.Equal(1, vm.VisualFrameIndex("anim.gal", 15));
        WriteSequence(Path.Combine(pack, "files", "anim.gal.frames"), "anim.gal", [100, 200]);
        files.ReloadAssetPacks();
        Assert.Equal(0, vm.VisualFrameIndex("anim.gal", 15));
    }

    [Fact]
    public void FrameSequenceAndCursorMatchingAreCaseInsensitiveWithoutCurCrossReplacement()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        File.WriteAllBytes(Path.Combine(game, "cursor.cur"), [1, 2, 3]);
        File.Copy(TestResources.FixturePath("render", "pic.gal"), Path.Combine(game, "magic.gal"));
        string pack = Directory.CreateDirectory(temp.File("pack")).FullName;
        string frames = Directory.CreateDirectory(Path.Combine(pack, "files", "Graphic", "MAGIC.GAL.frames")).FullName;
        using (var output = File.Create(Path.Combine(frames, "0000.png"))) StandardImageCodec.WritePng(new(4, 2, new byte[4 * 2 * 4]), output);
        WriteSequence(frames, "Graphic/MAGIC.GAL", [33]);
        File.WriteAllBytes(Path.Combine(pack, "files", "cursor.png"), [9, 9, 9]);
        using var files = GameFileSystem.Open(game); files.MountAssetPack(pack);
        Assert.True(files.Resolve(@"graphic\magic.gal")!.IsFrameSequence);
        Assert.Equal(GameFileLayer.Loose, files.Resolve("cursor.cur")!.Layer);
        Assert.Equal(new byte[] { 1, 2, 3 }, files.ReadAllBytes("cursor.cur"));
    }

    [Fact]
    public void PureResourcePacksAreRecognizedByTranslationSourceDiscovery()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string pack = Directory.CreateDirectory(temp.File("pure-assets")).FullName;
        string filesDirectory = Directory.CreateDirectory(Path.Combine(pack, "files")).FullName;
        File.WriteAllBytes(Path.Combine(filesDirectory, "sprite.png"), [4, 5, 6]);
        File.WriteAllText(Path.Combine(pack, "assets.json"), """{"version":1}""");
        var identified = TranslationSources.Identify(pack);
        Assert.Single(identified.Packages);
        Assert.True(TranslationSources.IsPackage(pack));
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        using var files = GameFileSystem.Open(game);
        var addition = files.TranslationSources.Add(pack);
        Assert.NotNull(addition);
        files.SetLanguage(addition!.First.Language);
        Assert.Equal(GameFileLayer.Translation, files.Resolve("sprite.png")!.Layer);
        Assert.Equal(new byte[] { 4, 5, 6 }, files.ReadAllBytes("sprite.png"));
    }

    [Fact]
    public void StaticWebpAndTiffDecodeThroughFfmpegWhenTheBundleIsAvailable()
    {
        string? directory = Environment.GetEnvironmentVariable("LM_FFMPEG_DIR");
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) Assert.Skip("Set LM_FFMPEG_DIR to the bundled FFmpeg directory.");
        var backend = new FfmpegBackend(directory);
        if (!backend.Available) Assert.Skip(backend.LastError!);
        var samples = new[]
        {
            ("webp", Convert.FromBase64String("UklGRjwAAABXRUJQVlA4IDAAAADQAQCdASoQAAgAAgA0JaACdLoB+AADsAD+8Oj3/yC5YXXI1/8gP+QH/ID/+PIAAAA="), 16, 8),
            ("tiff", Convert.FromBase64String("SUkqAAgAAAAIAAABAwABAAAAAQAAAAEBAwABAAAAAQAAAAIBAwABAAAACAAAAAMBAwABAAAAAQAAAAYBAwABAAAAAQAAABEBBAABAAAAbgAAABYBBAABAAAAAQAAABcBBAABAAAAAQAAAAAAAAB/"), 1, 1),
        };
        foreach (var (_, bytes, width, height) in samples)
        {
            Assert.True(FfmpegImageDecoder.TryDecode(backend, bytes, out var frames, out var delays));
            Assert.NotEmpty(frames); Assert.Equal(frames.Length, delays.Length);
            Assert.All(frames, frame => Assert.Equal((width, height), (frame.Width, frame.Height)));
        }
    }

    [Fact]
    public void ReloadAssetPacksRebuildsTheO1Index()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        File.WriteAllBytes(Path.Combine(game, "sprite.gal"), [1]);
        string pack = MakePack(temp.File("pack"), "before");
        using var files = GameFileSystem.Open(game); files.MountAssetPack(pack);
        Assert.Equal("before", Encoding.UTF8.GetString(files.ReadAllBytes("sprite.gal")));
        File.WriteAllBytes(Path.Combine(pack, "files", "sprite.png"), Encoding.UTF8.GetBytes("after"));
        files.ReloadAssetPacks();
        Assert.Equal("after", Encoding.UTF8.GetString(files.ReadAllBytes("sprite.gal")));
    }

    [Fact]
    public void ExportAndImportMediaWriteManifestsWithoutTouchingSource()
    {
        string root = TestArtifacts.DirectoryFor("media-cli");
        string export = Path.Combine(root, "export"), pack = Path.Combine(root, "imported");
        Directory.CreateDirectory(root);
        string sourceGal = TestResources.FixturePath("evt10", "anim.gal"); long sourceStamp = File.GetLastWriteTimeUtc(sourceGal).Ticks;
        var output = new StringWriter(); var error = new StringWriter();
        int exportCode = CliApplication.Run(["export-media", TestResources.FixturesDirectory, export, "--overwrite", "--json"], output, error);
        Assert.True(exportCode == 0, error.ToString());
        using (var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(export, "media-manifest.json"))))
            Assert.Contains(manifest.RootElement.GetProperty("items").EnumerateArray(), item => item.GetProperty("frameCount").GetInt32() == 3);
        output.GetStringBuilder().Clear(); error.GetStringBuilder().Clear();
        int importCode = CliApplication.Run(["import-media", TestResources.FixturesDirectory, export, pack, "--overwrite", "--fit", "contain", "--json"], output, error);
        Assert.True(importCode == 0, error.ToString());
        var assets = MediaOverrideManifest.Read(Path.Combine(pack, "assets.json"));
        Assert.Equal((1, MediaFitMode.Contain), (assets.Version, assets.DefaultFit));
        Assert.True(File.Exists(Path.Combine(pack, "import-media-report.json")));
        Assert.Equal(sourceStamp, File.GetLastWriteTimeUtc(sourceGal).Ticks);
    }

    [Fact]
    public void FfmpegImageAndVideoReplacementIsGatedByAvailableBundle()
    {
        string? directory = Environment.GetEnvironmentVariable("LM_FFMPEG_DIR");
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) Assert.Skip("Set LM_FFMPEG_DIR to the bundled FFmpeg directory.");
        string media = Environment.GetEnvironmentVariable("LM_TEST_MEDIA") ?? Path.Combine(TestArtifacts.DirectoryFor("media-cli"), "missing");
        if (!Directory.Exists(media) || !File.Exists(Path.Combine(media, "movie.avi"))) Assert.Skip("Set LM_TEST_MEDIA to generated FFmpeg media.");
        var backend = new FfmpegBackend(directory);
        if (!backend.Available) Assert.Skip(backend.LastError!);
        Assert.True(FfmpegImageDecoder.TryDecode(backend, File.ReadAllBytes(Path.Combine(media, "movie.avi")), out var frames, out var delays));
        Assert.NotEmpty(frames); Assert.Equal(frames.Length, delays.Length); Assert.All(frames, frame => Assert.True(frame.Width > 0 && frame.Height > 0));
        var asset = backend.Prepare(File.ReadAllBytes(Path.Combine(media, "movie.avi")));
        Assert.NotNull(asset); Assert.True(asset.Info.HasVideo);
    }

    private static string MakePack(string root, string value)
    {
        string files = Directory.CreateDirectory(Path.Combine(root, "files")).FullName;
        File.WriteAllBytes(Path.Combine(files, "sprite.png"), Encoding.UTF8.GetBytes(value));
        File.WriteAllText(Path.Combine(root, "assets.json"), """{"version":1,"defaultFit":"contain"}""");
        return root;
    }

    private static string MakeFramePack(string root, string source, int[] delays)
    {
        string frames = Directory.CreateDirectory(Path.Combine(root, "files", "anim.gal.frames")).FullName;
        for (int i = 0; i < delays.Length; i++)
            using (var output = File.Create(Path.Combine(frames, $"{i:D4}.png"))) StandardImageCodec.WritePng(new(16, 8, new byte[16 * 8 * 4]), output);
        WriteSequence(frames, source, delays); File.WriteAllText(Path.Combine(root, "assets.json"), """{"version":1}"""); return root;
    }

    private static void WriteSequence(string directory, string source, int[] delays)
    {
        File.WriteAllText(Path.Combine(directory, "frames.json"), JsonSerializer.Serialize(new { version = 1, source, width = 16, height = 8,
            frames = delays.Select((delay, i) => new { file = $"{i:D4}.png", delayMs = delay }) }));
    }

    private static class MediaCommandSupportForTest
    {
        public static void WriteSequence(string directory, string source, int width, int height, (string File, int Delay)[] frames) =>
            File.WriteAllText(Path.Combine(directory, "frames.json"), JsonSerializer.Serialize(new { version = 1, source, width, height,
                frames = frames.Select(f => new { file = f.File, delayMs = f.Delay }) }));
    }
}
