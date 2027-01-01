using System.Runtime.InteropServices;
using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Shell;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class OnDemandPresentTests
{
    [Fact]
    public void OnlyCappedRealtimeFramesWithoutCaptureOrPresentationHooksCanSkipSwaps()
    {
        var options = new GameOptions("game");
        Assert.True(GameApplication.CanSkipPresent(options, 60));
        Assert.True(GameApplication.CanSkipPresent(options with { Hidden = true }, 10));
        Assert.False(GameApplication.CanSkipPresent(options, 0));
        foreach (var run in new[] { options with { VirtualTime = true }, options with { Scenario = "route" },
            options with { Presented = _ => { } }, options with { ScreenshotDirectory = "shots" }, options with { CaptureTimesMs = [100] } })
            Assert.False(GameApplication.CanSkipPresent(run, 60));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HiddenWindowPollAndSwapPreserveTheSameInputEdgesAndFinalPixels(bool swap)
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 on Windows.");
        using var window = new PlayerWindow(80, 60, 80, 60, true);
        using var fonts = new FontProvider(new());
        using var renderer = new PresentationRenderer(80, 60, 80, 60, fonts);
        renderer.SetScene(new([new SolidItem(new(2, 5, 32, 17), new(15, 105, 221))]));
        renderer.Render(default); var pixels = renderer.Capture().Pixels;
        void Pump() { if (swap) renderer.Present(); else Raylib.PollInputEvents(); }
        void Post(uint message, nuint w = 0, nint l = 0) => Assert.True(PathNative.PostMessageW(window.Handle, message, w, l));
        for (int i = 0; i < 8; i++) Pump();
        window.TakeRepaintRequested(); Assert.False(window.TakeRepaintRequested());
        Post(0x000f); Pump(); Assert.True(window.TakeRepaintRequested()); Assert.False(window.TakeRepaintRequested());
        Post(0x100, 'Z', 0x002c0001); Post(0x201, 1, 0x000a000a); Pump();
        var down = window.ReadInput();
        Assert.True(Raylib.IsKeyPressed(KeyboardKey.Z)); Assert.Contains((int)KeyboardKey.Z, down.PressedKeys);
        Assert.True(down.LeftPressed); Assert.False(down.LeftReleased);
        for (int i = 0; i < 5; i++)
        {
            Pump(); var held = window.ReadInput();
            Assert.False(Raylib.IsKeyPressed(KeyboardKey.Z)); Assert.Contains((int)KeyboardKey.Z, held.DownKeys);
            Assert.False(held.LeftPressed); Assert.False(held.LeftReleased);
        }
        Post(0x101, 'Z', unchecked((int)0xc02c0001)); Post(0x202, 0, 0x000a000a); Pump();
        var up = window.ReadInput();
        Assert.True(Raylib.IsKeyReleased(KeyboardKey.Z)); Assert.Contains((int)KeyboardKey.Z, up.ReleasedKeys);
        Assert.True(up.LeftReleased); Assert.False(up.LeftPressed);
        Pump(); Assert.False(Raylib.IsKeyReleased(KeyboardKey.Z)); Assert.False(window.ReadInput().LeftReleased);
        Post(0x102, '中', 1); Pump();
        Assert.Equal("中", window.ReadInput().Text); Assert.Equal((int)'中', Raylib.GetCharPressed()); Assert.Equal(0, Raylib.GetCharPressed());
        string path = Path.Combine(TestArtifacts.DirectoryFor("input-pump"), "拖放.txt"); File.WriteAllText(path, "drop");
        PostDrop(window.Handle, path); Pump();
        Assert.True(Raylib.IsFileDropped()); Assert.Equal(path, Assert.Single(Raylib.GetDroppedFiles())); Assert.False(Raylib.IsFileDropped());
        Assert.Equal(pixels, renderer.Capture().Pixels);
        window.SetScale(1); Assert.True(window.TakeRepaintRequested());
        Post(0x10); Pump();
        if (!window.ShouldClose) { Pump(); Assert.True(window.ShouldClose); }
    }

    private static void PostDrop(nint hwnd, string path)
    {
        // A Unicode DROPFILES header followed by a double-NUL terminated list. GLFW takes ownership.
        const int header = 20;
        byte[] names = Encoding.Unicode.GetBytes(path + "\0\0");
        nint handle = GlobalAlloc(0x42, (nuint)(header + names.Length));
        Assert.NotEqual(0, handle);
        try
        {
            nint data = GlobalLock(handle); Assert.NotEqual(0, data);
            try
            {
                Marshal.WriteInt32(data, 0, header); Marshal.WriteInt32(data, 16, 1);
                Marshal.Copy(names, 0, data + header, names.Length);
            }
            finally { GlobalUnlock(handle); }
            Assert.True(PathNative.PostMessageW(hwnd, 0x233, (nuint)handle, 0));
            handle = 0;
        }
        finally { if (handle != 0) GlobalFree(handle); }
    }

    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);

    [Fact]
    public void StaticGameKeepsUpdatingAtSixtyHzAndWakesOnDamageInputSceneAndCapture()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 on Windows.");
        string root = TestArtifacts.DirectoryFor("on-demand/" + Guid.NewGuid().ToString("N"));
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName, save = Path.Combine(root, "save");
        var script = new LsbScript(); var wait = new LsbCommand { Type = CommandType.Wait, NotUpdate = 1 };
        wait.Arguments["Time"] = ExpressionParser.Parse("60000"); wait.Arguments["Calc"] = ExpressionParser.Parse("TRUE");
        wait.Arguments["StopEvent"] = ExpressionParser.Parse("FALSE"); script.Commands.Add(wait);
        File.WriteAllBytes(Path.Combine(game, "ゲームメイン.lsb"), script.Write());
        List<long> swaps = [], times = [];
        var result = GameApplication.Execute(new(game)
        {
            Hidden = true, NoAudio = true, MidiBank = "none", Width = 160, Height = 120, Frames = 140, CollectCoverage = true, SaveDirectory = save,
            FrameObserver = f =>
            {
                int frame = swaps.Count;
                Assert.Equal(frame, f.Vm.Coverage!.Updates);
                swaps.Add(f.PresentCount); times.Add(f.Vm.Now);
                void Post(uint message, nuint w = 0, nint l = 0) => Assert.True(PathNative.PostMessageW(f.Window!.Handle, message, w, l));
                // Messages enter the pump at the end of this frame; the next frame consumes the edge.
                switch (frame)
                {
                    case 70: Post(0x000f); break;
                    case 77: Post(0x100, 'Z', 0x002c0001); break;
                    case 78: Assert.True(Raylib.IsKeyPressed(KeyboardKey.Z)); Assert.Contains((int)'Z', f.Vm.Input.KeysClicked); break;
                    case 84: Post(0x101, 'Z', unchecked((int)0xc02c0001)); break;
                    case 85: Assert.True(Raylib.IsKeyReleased(KeyboardKey.Z)); Assert.Contains((int)'Z', f.Vm.Input.KeysReleased); break;
                    case 91: Post(0x201, 1, 0x000a000a); break;
                    case 92: Assert.True(Raylib.IsMouseButtonPressed(MouseButton.Left)); break;
                    case 98: Post(0x202, 0, 0x000a000a); break;
                    case 99: Assert.True(Raylib.IsMouseButtonReleased(MouseButton.Left)); break;
                    case 105:
                        var sprite = f.Vm.Scene.Create("sprite", SceneObjectKind.Image);
                        sprite.Set(PropertyType.PR_SOURCE, "$FFFFFF"); sprite.Set(PropertyType.PR_WIDTH, 800); sprite.Set(PropertyType.PR_HEIGHT, 600);
                        break;
                    case 111: f.CaptureName = "idle"; break;
                    case 117: Post(0x100, 0x7b, 0x00580001); Post(0x101, 0x7b, unchecked((int)0xc0580001)); break;
                    case 125: Post(0x10); break;
                }
            }
        });
        Assert.Empty(result.Errors); Assert.Equal("script", Assert.Single(result.Captures).Kind);
        Assert.InRange(swaps.Count, 126, 127); Assert.Equal(swaps.Count, result.Coverage!.Updates);
        Assert.Equal(3, swaps[3] - swaps[0]); Assert.Equal(swaps[10], swaps[70]);
        Assert.InRange(times[70] - times[10], 950, 1200);
        foreach (int wake in new[] { 71, 78, 85, 92, 99, 105, 111, 118 })
        {
            Assert.Equal(swaps[wake - 1], swaps[wake]);
            Assert.Equal(swaps[wake] + 1, swaps[wake + 1]);
            Assert.Equal(swaps[wake] + 3, swaps[wake + 3]);
            Assert.Equal(swaps[wake + 3], swaps[wake + 4]);
        }
        var png = Assert.Single(Directory.GetFiles(Path.Combine(save, "screenshots"), "*.png"));
        var image = StandardImageCodec.Decode(File.ReadAllBytes(png));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, image.Pixels.AsSpan(image.Pixels.Length / 2, 4).ToArray());
    }
}
