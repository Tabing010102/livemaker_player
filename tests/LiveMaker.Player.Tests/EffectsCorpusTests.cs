using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class EffectsCorpusTests
{
    private sealed record Occurrence(string Script, int Pc, uint Line, int Glyph, string[] Parameters, int Wipe, int Time);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public void SampleNaturalDialogueDrawsBothExpressionLayersAboveTheBody()
    {
        string game = Require("LM_SAMPLE_GAME"), root = TestArtifacts.DirectoryFor("sample-face");
        string[] expressions = ["真面目", "考える"];
        var captured = new HashSet<string>();
        var result = GameApplication.Execute(new(game)
        {
            Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 90000, ExitAfterPages = 11,
            ScreenshotDirectory = root, SaveDirectory = Path.Combine(root, "saves-" + Guid.NewGuid().ToString("N")),
            FrameDriver = frame =>
            {
                var vm = frame.Vm; var face = vm.Scene.Find("表情"); var body = vm.Scene.Find("素体");
                string source = face?.Get(PropertyType.PR_SOURCE).AsString() ?? "";
                string? expression = expressions.FirstOrDefault(e => source.EndsWith("【表情普】" + e + ".gal", StringComparison.Ordinal));
                if (expression is not null && !captured.Contains(expression) && face is not null && body is not null && vm.Scene.InPrimary(face)
                    && (vm.Flip?.Progress(frame.Now) ?? 1) >= 1 && vm.Scene.Objects.Any(o => o.TextPlayback is { AtPageBoundary: true, DisplayOnly: false }))
                {
                    Assert.Equal(body.Get(PropertyType.PR_LEFT), face.Get(PropertyType.PR_LEFT));
                    Assert.Equal(300, face.Get(PropertyType.PR_LEFT).AsInt()); Assert.Equal(250, face.Get(PropertyType.PR_PRIORITY).AsInt());
                    Assert.True(face.Get(PropertyType.PR_PRIORITY).AsInt() > body.Get(PropertyType.PR_PRIORITY).AsInt());
                    Assert.True(vm.Files!.Exists(source));
                    frame.CaptureName = expression == expressions[0] ? "face-serious" : "face-thinking"; captured.Add(expression);
                    File.WriteAllText(Path.Combine(root, frame.CaptureName + ".json"), JsonSerializer.Serialize(new
                    {
                        frame.Now, vm.Location, vm.PageCount, Expression = expression,
                        Objects = new[] { face, body }.Select(o => new { o.Name, o.Parent, o.Order, Properties = o.Properties.ToDictionary(p => p.Key.ToString(), p => p.Value.AsString()) })
                    }, Json));
                }
                else if (frame.Now % 160 == 0) frame.Input.AutoClick();
            }
        });
        File.WriteAllText(Path.Combine(root, "result.json"), JsonSerializer.Serialize(result, Json));
        Assert.Empty(result.Errors); Assert.Equal(expressions.Order(), captured.Order());
        Assert.Equal(2, result.Captures.Count(c => c.Kind == "script"));
    }

    [Fact]
    public void SampleAllSixteenDynamicWipesReplayThroughTheNovelEventHandler()
    {
        string game = Require("LM_SAMPLE_GAME");
        using var files = GameFileSystem.Open(game);
        using var window = new PlayerWindow(800, 600, 800, 600, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(800, 600, 800, 600, fonts);
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        var sources = new VfsScriptSource(files, new());
        var occurrences = new List<Occurrence>();
        foreach (var entry in files.Archive!.Entries.Where(e => e.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)))
        {
            var script = sources.Load(entry.Name);
            for (int pc = 0; pc < script.Commands.Count; pc++)
            {
                var command = script.Commands[pc]; if (command.Text is null) continue;
                for (int glyph = 0; glyph < command.Text.Glyphs.Count; glyph++)
                {
                    if (command.Text.Glyphs[glyph] is not EventGlyph e) continue;
                    int field = e.Name switch { "CREATECG" => 8, "CHANGECG" => 4, "DELETECG" => 2, _ => -1 };
                    if (field < 0 || e.Parameters.Count <= field + 1) continue;
                    if (int.TryParse(e.Parameters[field].TrimEnd('!'), CultureInfo.InvariantCulture, out int wipe)
                        && int.TryParse(e.Parameters[field + 1], CultureInfo.InvariantCulture, out int time) && time > 0)
                        occurrences.Add(new(entry.Name, pc, command.LineNumber, glyph, e.Parameters.ToArray(), wipe, time));
                }
            }
        }
        var representatives = occurrences.GroupBy(e => e.Wipe).OrderBy(g => g.Key)
            .Select(g => g.OrderBy(e => e.Parameters[0] == "CREATECG" ? 0 : 1).First()).ToArray();
        Assert.Equal(16, representatives.Length);
        string root = TestArtifacts.DirectoryFor("sample-effects");
        File.WriteAllText(Path.Combine(root, "representatives.json"), JsonSerializer.Serialize(representatives, Json));
        foreach (var occurrence in representatives)
        {
            using var vm = LmVm.FromGame(files, new() { InstantText = true });
            long now = 0;
            for (; now < 60000 && vm.PageCount < 2 && vm.State != VmState.Faulted; now += 16) { if (now % 160 == 0) vm.AutoInput(); vm.Update(now); }
            Assert.Empty(vm.Diagnostics.Errors); Assert.True(vm.PageCount >= 2);
            var message = vm.Scene.Objects.Last(o => o.TextPlayback is not null);
            vm.SetProperty(message.Name, PropertyType.PR_TEXTPAUSED, true);
            var setup = new List<string[]>();
            if (occurrence.Parameters[0] != "CREATECG")
            {
                var earlier = sources.Load(occurrence.Script).Commands.Take(occurrence.Pc + 1).SelectMany((c, pc) =>
                    (c.Text?.Glyphs.Take(pc == occurrence.Pc ? occurrence.Glyph : int.MaxValue).OfType<EventGlyph>() ?? []));
                foreach (string name in occurrence.Parameters[1].Split(','))
                {
                    var previous = earlier.LastOrDefault(e => e.Name is "CREATECG" or "CHANGECG" && e.Parameters.Count > 3 && e.Parameters[1] == name);
                    if (previous is null) continue;
                    var parameters = previous.Parameters.ToArray(); int field = previous.Name == "CREATECG" ? 8 : 4;
                    if (parameters.Length <= field + 1) continue;
                    // Establish this branch's prior image without spending its transition time.
                    parameters[field] = "0"; parameters[field + 1] = "0"; setup.Add(parameters);
                    vm.QueueObjectEvent(message, PropertyType.PR_ONNOTIFY, parameters);
                }
                for (int i = 0; i < 256; i++, now += 4) vm.Update(now);
            }
            var presenter = new ScenePresenter(vm, media, text, fonts);
            renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.FromMilliseconds(now), false);
            vm.QueueObjectEvent(message, PropertyType.PR_ONNOTIFY, occurrence.Parameters);
            long injected = now, deadline = now + occurrence.Time + 15000;
            FlipState? active = null, seen = vm.Flip;
            int capture = 0; var evidence = new List<object>();
            for (; now < deadline && capture < 5 && vm.State != VmState.Faulted; now += 4)
            {
                vm.Update(now); var scene = presenter.Build();
                if (vm.Flip is { } flip && !ReferenceEquals(flip, seen))
                {
                    renderer.TransitionTo(scene, new TransitionSettings((FlipEffect)flip.Wipe, flip.Reverse, flip.Parameter0, flip.Parameter1, flip.DifferenceOnly,
                        flip.Source.Length > 0 ? media.Image(flip.Source) : null), TimeSpan.FromMilliseconds(flip.DurationMs), TimeSpan.FromMilliseconds(flip.StartMs));
                    seen = flip;
                    if (flip.Wipe == occurrence.Wipe && flip.DurationMs > 0 && flip.StartMs >= injected) active = flip;
                }
                else renderer.SetScene(scene);
                renderer.Render(TimeSpan.FromMilliseconds(now), false);
                if (active is null || active.Progress(now) < capture / 4.0) continue;
                string path = Path.Combine(root, $"wipe-{occurrence.Wipe:D2}-{capture}.png"); renderer.SavePng(path);
                evidence.Add(new { now, occurrence.Script, occurrence.Pc, occurrence.Line, occurrence.Glyph, Setup = setup, Flip = active, Progress = active.Progress(now), path,
                    Hash = Convert.ToHexString(SHA256.HashData(renderer.Capture().Pixels)) });
                capture++;
            }
            File.WriteAllText(Path.Combine(root, $"wipe-{occurrence.Wipe:D2}.json"), JsonSerializer.Serialize(evidence, Json));
            Assert.Empty(vm.Diagnostics.Errors);
            Assert.True(capture == 5, $"Wipe {occurrence.Wipe}: {capture} frames at {vm.Location}, actual={vm.Flip}");
            Assert.True(Enumerable.Range(0, 5).Select(i => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, $"wipe-{occurrence.Wipe:D2}-{i}.png"))))).Distinct().Count() >= 3,
                $"Wipe {occurrence.Wipe} did not visibly change its prepared scene.");
            Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Kind == "wipe");
            renderer.Render(TimeSpan.FromMilliseconds(deadline), false);
        }
    }

    [Fact]
    public void SampleThumbnailZoomAndAnonymousTitleFadeUseOriginalMotionCommands()
    {
        string game = Require("LM_SAMPLE_GAME"); using var files = GameFileSystem.Open(game);
        using var window = new PlayerWindow(320, 240, 640, 480, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(320, 240, 640, 480, fonts);
        var sources = new VfsScriptSource(files, new());
        var motions = files.Archive!.Entries.Where(e => e.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase))
            .SelectMany(e => sources.Load(e.Name).Commands.Select((c, pc) => (Path: e.Name, Command: c, Pc: pc))).Where(e => e.Command.Type == CommandType.PropMotion).ToArray();
        Assert.Equal(26, motions.Length);
        var eval = new ExpressionRuntime();
        var zoom = motions.Where(m => Constant(m.Command, "Value") == 288 && Constant(m.Command, "Time") == 200).Take(2).ToArray();
        var fade = motions.First(m => m.Command.Get<LiveParser>("Name").Operations.Count == 0 && Constant(m.Command, "Value") == 0);
        Assert.Equal(2, zoom.Length);
        var script = new LsbScript { Version = 117 }; script.Commands.AddRange(zoom.Select(m => m.Command)); script.Commands.Add(fade.Command);
        var memory = new MemoryScriptSource(); memory.Add("motion.lsb", script);
        var main = new LsbScript { Version = 117 };
        var wait = new LsbCommand { Type = CommandType.Wait, NotUpdate = 1 };
        wait.Arguments["Calc"] = ExpressionParser.Parse("TRUE"); wait.Arguments["Time"] = ExpressionParser.Parse("10000"); main.Commands.Add(wait); memory.Add("main.lsb", main);
        using var vm = new LmVm(memory) { Files = files }; vm.Start("main.lsb");
        var target = vm.Scene.Create("thumbnail", SceneObjectKind.Image);
        string source = files.Archive.Entries.First(e => e.Name.EndsWith("背景ベース.gal", StringComparison.Ordinal)).Name;
        vm.SetProperty(target.Name, PropertyType.PR_SOURCE, source);
        vm.SetProperty(target.Name, PropertyType.PR_LEFT, 40); vm.SetProperty(target.Name, PropertyType.PR_TOP, 55);
        vm.SetProperty(target.Name, PropertyType.PR_WIDTH, 200); vm.SetProperty(target.Name, PropertyType.PR_HEIGHT, 150);
        target.Set(PropertyType.PR_ONNOTIFY, "motion.lsb");
        string titleName = eval.Evaluator.Evaluate(fade.Command.Get<LiveParser>("ObjName")).AsString();
        var title = vm.Scene.Create(titleName, SceneObjectKind.Box); title.Set(PropertyType.PR_LEFT, 30); title.Set(PropertyType.PR_TOP, 15);
        title.Set(PropertyType.PR_WIDTH, 230); title.Set(PropertyType.PR_HEIGHT, 20); title.Set(PropertyType.PR_COLOR, 0xffffff);
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media); var presenter = new ScenePresenter(vm, media, text, fonts);
        vm.Update(0); vm.QueueObjectEvent(target, PropertyType.PR_ONNOTIFY); vm.Update(0);
        var evidence = new List<object>();
        for (int now = 0; now <= 450; now += 10)
        {
            vm.Update(now);
            if (now % 50 != 0) continue;
            renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.FromMilliseconds(now), false);
            string path = Path.Combine(TestArtifacts.DirectoryFor("sample-motion"), $"motion-{now:D3}.png"); renderer.SavePng(path);
            evidence.Add(new { now, Zoom = target.Get(PropertyType.PR_ZOOMX).AsInt(), Alpha = title.Get(PropertyType.PR_ALPHA).AsInt(), path });
        }
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("sample-motion"), "sequence.json"), JsonSerializer.Serialize(new { Commands = zoom.Select(m => new { m.Path, m.Pc }).Append(new { fade.Path, fade.Pc }), Frames = evidence }, Json));
        Assert.Equal(288, target.Get(PropertyType.PR_ZOOMX).AsInt()); Assert.Equal(0, title.Get(PropertyType.PR_ALPHA).AsInt());
        Assert.DoesNotContain(vm.Scene.Objects, o => o.Kind == SceneObjectKind.PropMotion); Assert.Empty(vm.Diagnostics.Errors);

        int? Constant(LsbCommand c, string field)
        {
            try { return eval.Evaluator.Evaluate(c.Get<LiveParser>(field)).AsInt(); } catch (ExpressionEvaluationException) { return null; }
        }
    }

    private static string Require(string name)
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for effect corpus captures.");
        string? root = Environment.GetEnvironmentVariable(name); if (root is null || !Directory.Exists(root)) Assert.Skip($"Set {name} for external resources.");
        return root;
    }
}
