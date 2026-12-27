using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Host;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class MediaOverridePresentationTests
{
    [Fact]
    public void MovieContainAddsABlackLetterboxBehindTheReplacementFrame()
    {
        string root = TestArtifacts.DirectoryFor("movie-letterbox");
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        File.WriteAllBytes(Path.Combine(game, "movie.mp4"), [1, 2, 3]);
        string pack = Directory.CreateDirectory(Path.Combine(root, "pack")).FullName;
        string files = Directory.CreateDirectory(Path.Combine(pack, "files")).FullName;
        using (var output = File.Create(Path.Combine(files, "movie.webm"))) StandardImageCodec.WritePng(new(160, 80, new byte[160 * 80 * 4]), output);
        File.WriteAllText(Path.Combine(pack, "assets.json"), "{\"formatVersion\":1,\"defaultFit\":\"contain\"}", Encoding.UTF8);

        using var vfs = GameFileSystem.Open(game); vfs.MountAssetPack(pack);
        using var video = new FixedVideoHost(new(160, 80));
        using var vm = new LmVm(new MemoryScriptSource(), video: video) { Files = vfs };
        var movie = vm.Scene.Create("movie", SceneObjectKind.Movie);
        vm.SetProperty(movie.Name, PropertyType.PR_SOURCE, "movie.mp4");
        vm.SetProperty(movie.Name, PropertyType.PR_LEFT, 0);
        vm.SetProperty(movie.Name, PropertyType.PR_TOP, 0);
        var media = new GameMediaCache(vfs, LmEncoding.Cp932);
        using var fonts = new FontProvider(new());
        var text = new VmTextMeasurer(fonts, media);
        var presenter = new ScenePresenter(vm, media, text, fonts);

        var scene = presenter.Build();
        var letterbox = Assert.Single(scene.Items.OfType<SolidItem>());
        var sprite = Assert.Single(scene.Items.OfType<SpriteItem>());
        Assert.Equal(new RectF(0, 0, 100, 100), letterbox.Destination);
        Assert.Equal(new TextColor(0, 0, 0, 255), letterbox.Color);
        Assert.Equal(new RectF(0, 25, 100, 50), sprite.Destination);
    }

    private sealed class FixedVideoHost(VideoSize size) : IVideoHost, IDisposable
    {
        private readonly RgbaImage frame = new(size.Width, size.Height, new byte[size.Width * size.Height * 4]);
        public void Load(string name, string source, ReadOnlyMemory<byte> data, long now) { }
        public void Play(string name, bool repeat, long now, double fadeInMs = 0) { }
        public void Stop(string name) { }
        public void SetPaused(string name, bool paused, long now) { }
        public void Seek(string name, double positionMs, long now) { }
        public void SetVolume(string name, double volume, double balance) { }
        public AudioPlayback GetPlayback(string name) => new(1000, 0, true, false, 0);
        public void Update(long now) { }
        public VideoSize GetSize(string name) => new(100, 100);
        public RgbaImage? GetFrame(string name) => frame;
        public void Dispose() { }
    }
}
