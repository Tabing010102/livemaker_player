using System.Numerics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;

[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace LiveMaker.Player.Tests;

public sealed class GameIntegrationTests
{
    [Fact]
    public void HiddenSampleReachesTitleAndTwoDialoguePagesThroughInput()
    {
        RequireGpu();
        var game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(game) || !Directory.Exists(game)) Assert.Skip("Set LM_SAMPLE_GAME for the Player acceptance test.");
        var result = GameApplication.Execute(new(game)
        {
            Hidden = true, VirtualTime = true, AutoClick = true, ExitAfterPages = 3, ExitMs = 35000,
            ScreenshotDirectory = Scratch("player-acceptance"), SaveDirectory = Scratch("player-saves")
        });
        Assert.Empty(result.Errors); Assert.DoesNotContain(result.State, new[] { VmState.Faulted, VmState.Terminated });
        Assert.Equal((800, 600), (result.Width, result.Height));
        Assert.Contains("スタート", result.Selections);
        var title = Assert.Single(result.Captures, c => c.Kind == "title");
        var pages = result.Captures.Where(c => c.Kind == "page").ToArray(); Assert.Equal(3, pages.Length);
        Assert.Contains("用意はよろしいですか", pages[1].Text, StringComparison.Ordinal);
        Assert.NotEqual(pages[1].Text, pages[2].Text); Assert.True(title.TimeMs < pages[0].TimeMs);
        foreach (var shot in result.Captures)
        {
            Assert.True(shot.TextElements > 0); Assert.True(shot.TextPixels > 100, $"Missing visible text in {shot.Kind} at {shot.TimeMs}: {shot.TextPixels}");
            var image = StandardImageCodec.Decode(File.ReadAllBytes(shot.Path));
            Assert.Equal((800, 600), (image.Width, image.Height));
            Assert.True(image.Pixels.Where((_, i) => i % 4 < 3).Count(v => v > 30) > 1000);
            Assert.All(image.Pixels.Where((_, i) => i % 4 == 3), a => Assert.Equal(255, a));
        }
    }

    [Fact]
    public void SceneHierarchyClipIndependentAlphaAndBackCaptureShareGeometry()
    {
        RequireGpu();
        var directory = Scratch("empty-game");
        using var files = GameFileSystem.Open(directory);
        using var window = new PlayerWindow(100, 100, 200, 240, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(100, 100, 200, 240, fonts);
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media) { OutputScale = 2 };
        var vm = new LmVm(new MemoryScriptSource(), textMeasurer: text);
        var parent = vm.Scene.Create("parent", SceneObjectKind.Box); parent.Set(PropertyType.PR_LEFT, 10); parent.Set(PropertyType.PR_TOP, 20);
        parent.Set(PropertyType.PR_ALPHA, 1); parent.Set(PropertyType.PR_CLIPWIDTH, 25); parent.Set(PropertyType.PR_CLIPHEIGHT, 25);
        var child = vm.Scene.Create("child", SceneObjectKind.Box, "parent"); child.Set(PropertyType.PR_WIDTH, 50); child.Set(PropertyType.PR_HEIGHT, 50); child.Set(PropertyType.PR_COLOR, 0xff);
        var back = vm.Scene.Create("back", SceneObjectKind.Box, SceneGraph.BackSurface); back.Set(PropertyType.PR_WIDTH, 100); back.Set(PropertyType.PR_HEIGHT, 100); back.Set(PropertyType.PR_COLOR, 0xff0000);
        var presenter = new ScenePresenter(vm, media, text, fonts);
        renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.Zero);
        var screen = new RendererScreenCapture { Renderer = renderer, Presenter = presenter };
        var front = screen.Capture(100, 100, false)!; var rear = screen.Capture(20, 20, true)!;
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, front.Pixels.AsSpan((21 * 100 + 11) * 4, 4).ToArray());
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, front.Pixels.AsSpan((46 * 100 + 36) * 4, 4).ToArray());
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, rear.Pixels.AsSpan(0, 4).ToArray());
        Assert.Equal(13, SceneInput.VirtualKey(257));
        vm.SetProperty("child", PropertyType.PR_ZOOMX, 128); Assert.Equal(.5, vm.GetProperty("child", PropertyType.PR_FLOATZOOMX).AsFloat());
        vm.SetProperty("child", PropertyType.PR_FLOATZOOMY, 2.0); Assert.Equal(512, vm.GetProperty("child", PropertyType.PR_ZOOMY).AsInt());
        parent.Set(PropertyType.PR_VISIBLE, false); Assert.Empty(presenter.Build().Items);
    }
    private static void RequireGpu()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for GPU integration tests.");
    }
    internal static string Scratch(string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var path = Path.Combine(Environment.GetEnvironmentVariable("LM_EVIDENCE_DIR") ?? Path.Combine(root?.FullName ?? throw new InvalidOperationException("Workspace not found."), "tmp", "player-tests"), name);
        Directory.CreateDirectory(path); return path;
    }
}
