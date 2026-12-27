using System.Text;
using System.Text.Json;
using LiveMaker.Cli;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Media;
using LiveMaker.Media.Video;
using LiveMaker.Tests.TestSupport;
using LiveMaker.Tests.Archive;

namespace LiveMaker.Tests.Media;

public sealed class MediaAssetsTests
{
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
        File.Copy(TestResources.FixturePath("render", "pic.gal"), Path.Combine(frames, "0000.png"));
        MediaCommandSupportForTest.WriteSequence(frames, "anim.gal", 16, 8, [("0000.png", 237)]);
        using var files = GameFileSystem.Open(game); files.MountAssetPack(pack);
        var resolved = files.Resolve("anim.gal")!;
        Assert.True(resolved.IsFrameSequence);
        var sequence = files.ReadFrameSequence(resolved);
        Assert.Equal(237, sequence.Frames.Single().DelayMs);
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
        Assert.True(File.Exists(Path.Combine(pack, "assets.json")));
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
        File.WriteAllText(Path.Combine(root, "assets.json"), "{\"formatVersion\":1,\"defaultFit\":\"contain\"}");
        return root;
    }

    private static class MediaCommandSupportForTest
    {
        public static void WriteSequence(string directory, string source, int width, int height, (string File, int Delay)[] frames) =>
            File.WriteAllText(Path.Combine(directory, "frames.json"), JsonSerializer.Serialize(new { version = 1, source, width, height,
                frames = frames.Select(f => new { file = f.File, delayMs = f.Delay }) }));
    }
}
