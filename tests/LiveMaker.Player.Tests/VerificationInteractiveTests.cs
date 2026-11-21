using System.Numerics;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Verification;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class VerificationInteractiveTests
{
    [Fact]
    public void Kit6UserPagesHaveReadableControlsAndVisibleInputFeedback()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        var sample = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(sample)) Assert.Skip("Set LM_SAMPLE_GAME.");
        var evidence = TestArtifacts.DirectoryFor("kit6-page-review");
        var kit = Path.Combine(evidence, "kit"); var prefix = Path.Combine(evidence, "runtime-prefix.bin");
        using (var input = File.OpenRead(Path.Combine(sample, "Game.exe")))
        { var bytes = new byte[1_977_856]; input.ReadExactly(bytes); File.WriteAllBytes(prefix, bytes); }
        try
        {
            VerificationKitBuilder.Build(new(kit, prefix, sample));
            foreach (string page in new[] { "input", "visual-input", "host", "focus" })
            {
                string directory = Path.Combine(evidence, page); int phase = 0; long next = 900;
                var result = GameApplication.Execute(new(Path.Combine(kit, "cases", page, "loose"))
                {
                    Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 10000,
                    SaveDirectory = Path.Combine(directory, "saves"), ScreenshotDirectory = directory,
                    FrameDriver = frame =>
                    {
                        if (frame.Now < next || frame.Vm.Scene.Find("stage") is null) return;
                        next = frame.Now + 160;
                        AssertUserTextFits640(frame.Presenter.Build(updateHits: false), page);
                        var buttons = frame.Vm.Scene.DrawOrder().Where(o => o.Kind == LiveMaker.Core.Vm.SceneObjectKind.Button).ToArray();
                        Assert.NotEmpty(buttons);
                        Assert.All(buttons, button =>
                        {
                            Assert.NotEmpty(button.Get(PropertyType.PR_TEXT).AsString());
                            Assert.Equal(0xffffff, button.Get(PropertyType.PR_FONTCOLOR).AsInt());
                        });
                        if (phase == 0) { frame.CaptureName = page + "-ready"; phase++; return; }
                        var point = page switch { "input" => new Vector2(80, 140), "visual-input" => new(120, 100), "host" => new(350, 265), _ => new(510, 405) };
                        string target = page switch { "input" => "A", "visual-input" => "map", "host" => "fade", _ => "focus_finish" };
                         if (phase == 1)
                         {
                            if (page == "input")
                            {
                                Assert.Equal("B", frame.Presenter.HitTest(new(270, 140), 1)?.Owner.Name);
                                Assert.NotEqual("B", frame.Presenter.HitTest(new(320, 140), 1)?.Owner.Name);
                            }
                            Assert.Equal(target, frame.Presenter.HitTest(point)?.Owner.Name);
                            frame.Input.Apply(Mouse((int)point.X, (int)point.Y)); phase++; return;
                        }
                        if (phase == 2) { frame.Input.Apply(Mouse((int)point.X, (int)point.Y, down: true)); phase++; return; }
                        if (phase == 3) { frame.Input.Apply(Mouse((int)point.X, (int)point.Y, up: true)); phase++; next = frame.Now + (page == "host" ? 2400 : 300); return; }
                        if (page == "visual-input" && phase >= 5)
                        {
                            if (phase == 5) { Assert.Equal("memo", frame.Presenter.HitTest(new(450, 150))?.Owner.Name); frame.Input.Apply(Mouse(450, 150, down: true)); }
                            else if (phase == 6) frame.Input.Apply(Mouse(450, 150, up: true));
                            else if (phase == 7) frame.Input.Apply(Mouse(450, 150) with { Text = "中文测试\n第二行" });
                            else if (phase == 8)
                            {
                                Assert.Contains("中文测试", frame.Vm.Scene.Find("memo")!.Get(PropertyType.PR_TEXT).AsString(), StringComparison.Ordinal);
                                frame.CaptureName = "memo-typed";
                                Assert.Equal("wave_button", frame.Presenter.HitTest(new(145, 345))?.Owner.Name);
                                frame.Input.Apply(Mouse(145, 345));
                            }
                            else if (phase == 9) frame.Input.Apply(Mouse(145, 345, down: true));
                            else if (phase == 10) frame.Input.Apply(Mouse(145, 345, up: true));
                            else { Assert.Contains("Wave clicks=1", frame.Vm.Scene.Find("wave-status")!.Get(PropertyType.PR_TEXT).AsString(), StringComparison.Ordinal); frame.CaptureName = "wave-clicked"; frame.Stop = true; }
                            phase++; return;
                        }
                        string status = page switch { "input" => "input-status", "visual-input" => "map-status", "host" => "host-status", _ => "focus-status" };
                        string text = frame.Vm.Scene.Find(status)!.Get(PropertyType.PR_TEXT).AsString();
                        Assert.Contains(page switch { "input" => "Event #", "visual-input" => "SELECT=1", "host" => "Fade complete #1", _ => "Finish received" }, text, StringComparison.Ordinal);
                        frame.CaptureName = page + "-feedback"; phase++; frame.Stop = page != "visual-input";
                    }
                });
                Assert.Empty(result.Errors); Assert.Equal(page == "visual-input" ? 12 : 5, phase);
                foreach (string name in new[] { page + "-ready", page + "-feedback" })
                {
                    var image = StandardImageCodec.Decode(File.ReadAllBytes(Path.Combine(directory, name + ".png")));
                    int bright = 0;
                    for (int y = 60; y < 470; y++) for (int x = 10; x < 630; x++)
                    { int p = (y * image.Width + x) * 4; if (image.Pixels[p] > 220 && image.Pixels[p + 1] > 220 && image.Pixels[p + 2] > 220) bright++; }
                    Assert.True(bright > 250, $"Unreadable controls: {name}");
                }
            }
        }
        finally { if (Directory.Exists(kit)) Directory.Delete(kit, true); File.Delete(prefix); }
    }

    [Fact]
    public void GeneratedTransientMenuShowsBothRowsAndSmokeCoordinatesHitTheirOwnChoices()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        var sample = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(sample)) Assert.Skip("Set LM_SAMPLE_GAME.");
        var evidence = TestArtifacts.DirectoryFor("verification-transient-menu-" + Guid.NewGuid().ToString("N"));
        var kit = Path.Combine(evidence, "kit"); var prefix = Path.Combine(evidence, "runtime-prefix.bin");
        using (var input = File.OpenRead(Path.Combine(sample, "Game.exe")))
        { var bytes = new byte[1_977_856]; input.ReadExactly(bytes); File.WriteAllBytes(prefix, bytes); }
        try
        {
            VerificationKitBuilder.Build(new(kit, prefix, sample));
            int phase = 0;
            var result = GameApplication.Execute(new(Path.Combine(kit, "cases", "transient-load", "loose"))
            {
                Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 2000,
                SaveDirectory = Path.Combine(evidence, "saves"), ScreenshotDirectory = evidence,
                FrameDriver = frame =>
                {
                    if (frame.Vm.Scene.Find("transient_mode") is not { } menu) return;
                    foreach (var (y, index) in new[] { (128, 0), (164, 1) })
                    {
                        var hit = frame.Presenter.HitTest(new(110, y)); Assert.NotNull(hit);
                        Assert.Same(menu, hit.Owner); Assert.Equal(index, hit.MenuIndex);
                    }
                    if (phase == 0) { frame.Input.Apply(Mouse(620, 460)); frame.CaptureName = "transient-normal"; }
                    else if (phase <= 2) { frame.Input.Apply(Mouse(110, phase == 1 ? 128 : 164)); frame.CaptureName = "transient-hover-" + phase; }
                    else frame.Stop = true;
                    phase++;
                }
            });
            Assert.Empty(result.Errors); Assert.Equal(4, phase);
            foreach (var name in new[] { "transient-normal", "transient-hover-1", "transient-hover-2" })
            {
                var image = StandardImageCodec.Decode(File.ReadAllBytes(Path.Combine(evidence, name + ".png")));
                // Exclude the heading and count bright glyph pixels inside each choice, including hover.
                foreach (var (top, bottom) in new[] { (102, 142), (146, 190) })
                {
                    int bright = 0;
                    for (int y = top; y < bottom; y++) for (int x = 42; x < 210; x++)
                    { int p = (y * image.Width + x) * 4; if (image.Pixels[p] > 180 && image.Pixels[p + 1] > 180) bright++; }
                    Assert.True(bright > 100, $"Invisible Menu row at {top}: {name} ({bright} pixels)");
                }
            }
        }
        finally { if (Directory.Exists(kit)) Directory.Delete(kit, true); File.Delete(prefix); }
    }

    [Fact]
    public void GeneratedInputAndHostProgramsRunThroughTheHiddenPlayer()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        var sample = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(sample)) Assert.Skip("Set LM_SAMPLE_GAME.");
        var evidence = TestArtifacts.DirectoryFor("verification-interactive-" + Guid.NewGuid().ToString("N"));
        var kit = Path.Combine(evidence, "kit");
        var prefix = Path.Combine(evidence, "runtime-prefix.bin");
        using (var input = File.OpenRead(Path.Combine(sample, "Game.exe")))
        { var bytes = new byte[1_977_856]; input.ReadExactly(bytes); File.WriteAllBytes(prefix, bytes); }
        try
        {
            VerificationKitBuilder.Build(new(kit, prefix, sample));
            int phase = 0, step = 0; long next = 0, hostStarted = 0;
            PlayerInput[] actions = [Mouse(80, 130, down: true), Mouse(400, 250), Mouse(400, 250, up: true),
                Mouse(80, 130, down: true), Mouse(400, 250), Mouse(80, 130), Mouse(80, 130, up: true),
                Mouse(240, 130, down: true), Mouse(240, 130, up: true), Mouse(460, 390, down: true), Mouse(460, 390, up: true)];
            var saves = Path.Combine(evidence, "saves");
            var result = GameApplication.Execute(new(Path.Combine(kit, "loose"))
            {
                Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 15000, SaveDirectory = saves,
                ScreenshotDirectory = Path.Combine(evidence, "captures"),
                FrameDriver = frame =>
                {
                    if (phase == 0 && frame.Vm.Scene.Find("menu") is not null)
                    { Assert.True(frame.Vm.SelectMenu("menu", 9)); phase = 1; }
                    else if (phase == 1 && frame.Vm.Scene.Find("A") is not null && frame.Now >= next && step < actions.Length)
                    { frame.Input.Apply(actions[step++], frame.Now); next = frame.Now + 64; }
                    else if (phase == 1 && frame.Vm.GetSaveCaption(18).Length > 0 && frame.Vm.Scene.Find("menu") is not null)
                    { Assert.True(frame.Vm.SelectMenu("menu", 11)); phase = 2; }
                    else if (phase == 2 && frame.Vm.Scene.Find("edit") is not null)
                    {
                        frame.Vm.FocusControl("edit"); frame.Input.Apply(Mouse(80, 150) with { Text = "中文检查", Composition = "pinyin", CompositionCursor = 2 }, frame.Now);
                        Assert.Contains("中文检查", frame.Vm.Scene.Find("edit")!.Get(PropertyType.PR_TEXT).AsString(), StringComparison.Ordinal);
                        frame.CaptureName = "host-synthetic-input"; frame.Vm.ActivateButton(frame.Vm.Scene.Find("fade")!); hostStarted = frame.Now; phase = 3;
                    }
                    else if (phase == 3 && frame.Now >= hostStarted + 2500)
                    {
                        Assert.Equal(500, frame.Vm.GetProperty("host_audio", PropertyType.PR_VOLUME).AsInt());
                        frame.Vm.SaveGame(19, "host synthetic input"); phase = 4; frame.Stop = true;
                    }
                }
            });
            Assert.Empty(result.Errors); Assert.Equal(4, phase);
            var save = SaveDatFile.Read(Path.Combine(saves, "save.dat"), new SaveReadOptions { ResolveCommand = (_, _) => SaveCommandKind.Wait });
            Assert.Equal("input", save.GetCaption(18)); Assert.Equal("host synthetic input", save.GetCaption(19));
            var observations = save.Entries.Single(e => e.Name == "GAMESAVEDATA18").Record!.Records("Variables");
            var events = observations.Single(v => v.Text("Name") == "vk_input_events").Record("Value").Records("Elements")[0].Text("Value");
            Assert.Contains("A:PR_ONMOUSEOUT", events, StringComparison.Ordinal); Assert.Contains("A:PR_ONNOTIFY", events, StringComparison.Ordinal);
            Assert.DoesNotContain("A:PR_ONLBTNDOWN", events, StringComparison.Ordinal); Assert.DoesNotContain("A:PR_ONLBTNUP", events, StringComparison.Ordinal);
        }
        finally { if (Directory.Exists(kit)) Directory.Delete(kit, true); File.Delete(prefix); }
    }

    private static PlayerInput Mouse(int x, int y, bool down = false, bool up = false) => new(new Vector2(x, y), true, down, up, false, 0, [], [], [], "", "", 0);

    private static void AssertUserTextFits640(PresentationList scene, string page)
    {
        foreach (var item in scene.Items)
        {
            if (item is TextItem text)
            {
                var size = text.Layout.Size;
                var corners = new[] { Vector2.Zero, new(size.X, 0), new(0, size.Y), size };
                var transformed = corners.Select(point => Vector2.Transform(text.Position + point, text.Transform)).ToArray();
                Assert.True(transformed.Min(point => point.X) >= -1.0f && transformed.Max(point => point.X) <= 641.0f,
                    $"{page}: text extends beyond the 640 logical-pixel canvas ({transformed.Min(point => point.X):F1}..{transformed.Max(point => point.X):F1})");
            }
            else if (item is WaveItem wave) AssertUserTextFits640(wave.Children, page);
            else if (item is CinemaTransitionItem transition)
            {
                AssertUserTextFits640(transition.From, page); AssertUserTextFits640(transition.To, page);
            }
        }
    }
}
