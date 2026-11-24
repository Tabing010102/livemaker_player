using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;
using LiveMaker.Tests.Cinema;

namespace LiveMaker.Player.Tests;

public sealed class CinemaPresentationTests
{
    [Fact]
    public void HiddenCinemaUsesTransformsUnclampedAdditiveTextAndDoubleBufferWipes()
    {
        RequireGpu();
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("empty-game"));
        using var window = new PlayerWindow(100, 100, 100, 100, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(100, 100, 100, 100, fonts);
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        var style = CinemaFixture.Transform with { Position = new(new(30, 20), new(30, 20)), ScaleX = new(2, 2), Rotation = new(45, 45), Opacity = new(600, 600) };
        var document = CinemaFixture.Document(new CinemaFixture.Track(new CinemaText("TEST", 0, "MS Gothic", 10, 0, 0, 0x404040, 1, style)));
        files.WriteAllBytes("mem:test/movie.lcm", document.OriginalBytes.Span);
        vm.Scene.Create("movie", SceneObjectKind.Cinema); vm.SetProperty("movie", PropertyType.PR_SOURCE, "mem:test/movie.lcm");
        var presenter = new ScenePresenter(vm, media, text, fonts);
        var words = Assert.Single(presenter.Build().Items.OfType<TextItem>());
        text.SetFontScale(200);
        Assert.Same(words.Layout, Assert.Single(presenter.Build().Items.OfType<TextItem>()).Layout);
        Assert.Equal(600, words.Alpha); Assert.NotEqual(Matrix3x2.Identity, words.Transform);
        // A half-grey source with strength 344 must exceed 128: clamping alpha at 511 loses this.
        renderer.SetScene(new([new SolidItem(new(10, 10, 10, 10), new(100, 0, 0)) { Alpha = 600, Transform = Matrix3x2.CreateTranslation(20, 0) }]));
        renderer.Render(TimeSpan.Zero, false);
        Assert.InRange(renderer.Capture().Pixels[(15 * 100 + 35) * 4], 134, 136);
        Assert.Equal(0, renderer.Capture().Pixels[(15 * 100 + 15) * 4]);
        PresentationList a = new([new SolidItem(new(0, 0, 100, 100), new(200, 0, 0))]);
        PresentationList b = new([new SolidItem(new(0, 0, 100, 100), new(0, 0, 200))]);
        var wipe = new CinemaTransitionItem(a, b, new(0, 0, 100, 100), 1, .5f, "", 0, 0, false);
        renderer.SetScene(new([new SolidItem(new(0, 0, 100, 100), new(0, 200, 0)), wipe])); renderer.Render(TimeSpan.Zero, false);
        var pixel = renderer.Capture().Pixels.AsSpan((50 * 100 + 50) * 4, 4).ToArray();
        Assert.InRange(pixel[0], 99, 102); Assert.InRange(pixel[2], 99, 102); Assert.Equal(0, pixel[1]); Assert.Equal(255, pixel[3]);
        renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("cinema-gpu"), "synthetic-fade.png"));
        // Also render actual Cinema text through the same shader; enlarge the canvas clip for the test.
        renderer.SetScene(new([words with { Clip = null }])); renderer.Render(TimeSpan.Zero, false);
        Assert.True(renderer.Capture().Pixels.Where((_, i) => i % 4 != 3).Count(v => v > 20) > 20);
        renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("cinema-gpu"), "transformed-text.png"));
        using var png = new MemoryStream();
        StandardImageCodec.WritePng(new RgbaImage(2, 2, [200, 0, 0, 255, 200, 0, 0, 255, 200, 0, 0, 255, 200, 0, 0, 255]), png);
        files.WriteAllBytes("mem:test/tile.gal", png.ToArray());
        void Load(CinemaDocument doc)
        {
            files.WriteAllBytes("mem:test/movie.lcm", doc.OriginalBytes.Span); vm.SetProperty("movie", PropertyType.PR_SOURCE, "mem:test/movie.lcm");
            renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.Zero, false);
        }
        Load(CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Tile())));
        var tiled = renderer.Capture();
        Assert.Equal(200, tiled.Pixels[0]); Assert.Equal(200, tiled.Pixels[5 * 4]); Assert.Equal(0, tiled.Pixels[3 * 4]);
        Load(CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Box())));
        var boxed = renderer.Capture(); Assert.Equal(255, boxed.Pixels[(4 * 100 + 3) * 4]); Assert.Equal(0, boxed.Pixels[(3 * 100 + 2) * 4]);
        Load(CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Image(CinemaFixture.Transform with
            { Position = new(new(12, 12), new(12, 12)), Rotation = new(90, 90) }, "tile.gal"))));
        var rotated = renderer.Capture(); Assert.Equal(200, rotated.Pixels[(12 * 100 + 10) * 4]); Assert.Equal(0, rotated.Pixels[(12 * 100 + 13) * 4]);
    }

    [Fact]
    public void HiddenOfficialTitleAnimationCompletesThenFirstDialogueAppears()
    {
        RequireGpu(); string official = RequireDirectory("LM_OFFICIAL_DIR");
        var directory = TestArtifacts.DirectoryFor("mes-control");
        var result = GameApplication.Execute(new(Path.Combine(official, "mes-control", "runimage"))
        {
            Hidden = true, VirtualTime = true, NoAudio = true, AutoClick = true, AutoClickAfterMs = 20000,
            CaptureTimesMs = [1000, 2500, 5000, 10000, 18000], ExitAfterPages = 1, ExitMs = 40000,
            ScreenshotDirectory = directory, SaveDirectory = TestArtifacts.DirectoryFor("mes-control-saves")
        });
        File.WriteAllText(Path.Combine(directory, "result.json"), JsonSerializer.Serialize(result, JsonOptions));
        Assert.Empty(result.Errors); Assert.Contains("はじめから", result.Selections);
        Assert.Single(result.Captures, c => c.Kind == "page"); Assert.Single(result.Captures, c => c.Kind == "title");
        Assert.Equal(5, result.Captures.Count(c => c.Kind == "timeline"));
        Assert.True(result.Captures.Single(c => c.Kind == "page").TextPixels > 100);
        Assert.True(result.Captures.Where(c => c.Kind == "timeline").Select(c => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(c.Path)))).Distinct().Count() > 2);
    }

    [Fact]
    public void HiddenSampleEventScenesRenderWhiteFlashAndCinemaCgSequences()
    {
        RequireGpu(); string game = RequireDirectory("LM_SAMPLE_GAME");
        using var files = GameFileSystem.Open(game);
        using var window = new PlayerWindow(800, 600, 800, 600, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(800, 600, 800, 600, fonts);
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        string[] targets = ["白フラッシュ0010秒.lmt", "侵攻図01.lcm"];
        var sources = new VfsScriptSource(files, new());
        var occurrences = files.Archive!.Entries.Where(e => e.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase))
            .SelectMany(e => sources.Load(e.Name).Commands.SelectMany((c, i) => (c.Text?.Glyphs.OfType<EventGlyph>() ?? [])
                .Where(g => g.Name == "CREATECG" && targets.Any(t => g.Payload.Text.Contains(t, StringComparison.Ordinal)))
                .Select(g => new { Script = e.Name, Command = i, Parameters = g.Parameters.ToArray() }))).ToArray();
        string directory = TestArtifacts.DirectoryFor("sample-cinema");
        File.WriteAllText(Path.Combine(directory, "occurrences.json"), JsonSerializer.Serialize(occurrences, JsonOptions));
        foreach (string target in targets)
        {
            var occurrence = occurrences.First(o => o.Parameters.Any(p => p.EndsWith(target, StringComparison.Ordinal)));
            var vm = LmVm.FromGame(files, new() { InstantText = true });
            long now = 0;
            for (; now < 60000 && vm.PageCount < 2 && vm.State != VmState.Faulted; now += 16) { if (now % 160 == 0) vm.AutoInput(); vm.Update(now); }
            Assert.Empty(vm.Diagnostics.Errors); Assert.True(vm.PageCount >= 2);
            var message = vm.Scene.Objects.Last(o => o.TextPlayback is not null);
            // Replay the real scene's event through the game's handler after normal initialization.
            // Narrative branches are independent of this focused timeline/rendering assertion.
            vm.QueueObjectEvent(message, PropertyType.PR_ONNOTIFY, occurrence.Parameters);
            var presenter = new ScenePresenter(vm, media, text, fonts);
            var captured = new HashSet<long>(); var evidence = new List<object>(); var hashes = new HashSet<string>();
            long deadline = now + 120000;
            for (; now < deadline && evidence.Count < (target.EndsWith(".lmt", StringComparison.Ordinal) ? 6 : 5) && vm.State != VmState.Faulted; now += 16)
            {
                vm.Update(now);
                var owner = vm.Scene.Objects.FirstOrDefault(o => o.Cinema?.Source.EndsWith(target, StringComparison.Ordinal) == true);
                if (owner?.Cinema is not { } cinema || !vm.Scene.InPrimary(owner)) continue;
                long interval = cinema.Motion is null ? Math.Max(1, cinema.Timeline.DurationFrames / 5) : 1;
                if (cinema.Frame % interval != 0 || !captured.Add(cinema.Frame)) continue;
                var list = presenter.Build(); Assert.NotEmpty(list.Items);
                renderer.SetScene(list); renderer.Render(TimeSpan.FromMilliseconds(now), false);
                string path = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(target)}-{cinema.Frame:D4}.png"); renderer.SavePng(path);
                var image = renderer.Capture(); hashes.Add(Convert.ToHexString(SHA256.HashData(image.Pixels)));
                evidence.Add(new { now, occurrence.Script, occurrence.Command, owner.Name, owner.Parent, cinema.Anchor, Motion = cinema.MotionState?.Element,
                    cinema.Source, cinema.Frame, cinema.Timeline.DurationFrames, path, Elements = list.Items.Count });
                File.WriteAllText(Path.Combine(directory, target + ".json"), JsonSerializer.Serialize(evidence, JsonOptions));
                if (cinema.Motion is not null && cinema.Frame is >= 2 and <= 4)
                {
                    Assert.Equal(255, image.Pixels[(100 * 800 + 400) * 4]);
                }
            }
            File.WriteAllText(Path.Combine(directory, target + ".json"), JsonSerializer.Serialize(evidence, JsonOptions));
            Assert.Empty(vm.Diagnostics.Errors);
            Assert.True(evidence.Count >= (target.EndsWith(".lmt", StringComparison.Ordinal) ? 6 : 5), $"{target}: only {evidence.Count} captures at {vm.Location}");
            Assert.True(hashes.Count >= 3, $"{target}: no visible animation");
        }
    }

    private static JsonSerializerOptions JsonOptions => new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static void RequireGpu() { if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for GPU integration tests."); }
    private static string RequireDirectory(string variable)
    {
        var path = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) Assert.Skip($"Set {variable} for external resources.");
        return path;
    }
}
