using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Text;
using LiveMaker.Player.Audio;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Overlay;
using Raylib_cs;

namespace LiveMaker.Player;

public sealed record GameOptions(string Game)
{
    public string? Language { get; init; }
    public string? TranslationsDirectory { get; init; }
    public string? Font { get; init; }
    public IReadOnlyList<LocalizationAction> LocalizationActions { get; init; } = [];
    public string? SaveDirectory { get; init; }
    public int? LoadSlot { get; init; }
    public string Encoding { get; init; } = "cp932";
    public string? SoundFont { get; init; } = Environment.GetEnvironmentVariable("LM_SOUNDFONT");
    public bool Hidden { get; init; }
    public bool NoAudio { get; init; }
    public bool VirtualTime { get; init; }
    public bool AutoClick { get; init; }
    public long AutoClickAfterMs { get; init; }
    public int FrameMs { get; init; } = 16;
    public int ClickMs { get; init; } = 160;
    public long ExitMs { get; init; } = 60000;
    public int Frames { get; init; } = int.MaxValue;
    public int Width { get; init; }
    public int Height { get; init; }
    public string? ScreenshotDirectory { get; init; }
    public long? ScreenshotMs { get; init; }
    public IReadOnlyList<long> CaptureTimesMs { get; init; } = [];
    public int ExitAfterPages { get; init; }
    public Action<GameFrame>? FrameDriver { get; init; }
}
/// <summary>Deterministic scripted input/capture hook. The application still owns the bounded window lifetime.</summary>
public sealed class GameFrame(LmVm vm, ScenePresenter presenter, SceneInput input, long now)
{
    public LmVm Vm { get; } = vm;
    public ScenePresenter Presenter { get; } = presenter;
    public SceneInput Input { get; } = input;
    public long Now { get; } = now;
    public string? CaptureName { get; set; }
    public bool Stop { get; set; }
}
public sealed record GameCapture(string Kind, string Path, long TimeMs, string Text, int TextElements, int TextPixels);
public sealed record GameRunResult(VmState State, long TimeMs, long Instructions, int Width, int Height, IReadOnlyList<GameCapture> Captures, IReadOnlyList<string> Selections, IReadOnlyList<string> Errors, IReadOnlyList<string> Missing)
{
    public IReadOnlyList<string> LocalizationChanges { get; init; } = [];
}

public static class GameApplication
{
    public static int Run(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal))
        {
            Console.WriteLine("""
                LiveMaker Player <Game.exe|directory> [--encoding cp932|gbk]
                  [--soundfont file.sf2] [--no-audio] [--width N] [--height N] [--save-dir DIR]
                  [--hidden] [--virtual-time] [--frames N] [--exit-ms N] [--auto-click] [--click-ms N]
                  [--capture-dir DIR] [--screenshot-ms N] [--exit-after-pages N]
                  [--capture-times N,N,...] [--auto-click-after-ms N] [--load-slot N]
                Captures: title.png at first menu, page-NNN.png at completed visible pages, time-N.png.
                --virtual-time consumes decoded audio offline. Default timeout: 60000 ms; 0 disables it.
                --demo uses the media demonstration options (--demo --help).
                """);
            Console.WriteLine(LocalizationPlayerOptions.Usage);
            return 0;
        }
        try
        {
            var options = new GameOptions(args[0]);
            for (int i = 1; i < args.Length; i++)
            {
                if (LocalizationPlayerOptions.TryParse(args, ref i, options, out var localized)) { options = localized; continue; }
                string Value() => ++i < args.Length ? args[i] : throw new ArgumentException("Missing option value.");
                int Number() => int.Parse(Value(), CultureInfo.InvariantCulture);
                options = args[i] switch
                {
                    "--encoding" => options with { Encoding = Value() },
                    "--save-dir" => options with { SaveDirectory = Value() },
                    "--load-slot" => options with { LoadSlot = Number() },
                    "--soundfont" => options with { SoundFont = Value() },
                    "--hidden" => options with { Hidden = true }, "--no-audio" => options with { NoAudio = true },
                    "--virtual-time" => options with { VirtualTime = true }, "--auto-click" => options with { AutoClick = true },
                    "--frames" => options with { Frames = Number() }, "--exit-ms" => options with { ExitMs = Number() },
                    "--frame-ms" => options with { FrameMs = Number() }, "--click-ms" => options with { ClickMs = Number() },
                    "--auto-click-after-ms" => options with { AutoClickAfterMs = Number() },
                    "--width" => options with { Width = Number() }, "--height" => options with { Height = Number() },
                    "--capture-dir" => options with { ScreenshotDirectory = Value() }, "--screenshot-ms" => options with { ScreenshotMs = Number() },
                    "--capture-times" => options with { CaptureTimesMs = Value().Split(',').Select(s => long.Parse(s, CultureInfo.InvariantCulture)).ToArray() },
                    "--exit-after-pages" => options with { ExitAfterPages = Number() },
                    _ => throw new ArgumentException($"Unknown option: {args[i]}")
                };
            }
            var result = Execute(options);
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return result.State == VmState.Faulted || options.ExitAfterPages > result.Captures.Count(c => c.Kind == "page") ? 1 : 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    public static GameRunResult Execute(GameOptions options)
    {
        if (options.FrameMs <= 0 || options.ClickMs <= 0 || options.Frames <= 0 || options.ExitMs < 0 || options.ExitAfterPages < 0) throw new ArgumentOutOfRangeException(nameof(options));
        var encoding = new LmEncoding(options.Encoding);
        var saveDirectory = options.SaveDirectory ?? VmSaveStore.DefaultDirectory(options.Game);
        using var files = GameFileSystem.Open(options.Game, options.Language, saveDirectory, encoding: encoding.GameEncoding, translationsDirectory: options.TranslationsDirectory);
        var project = VmProjectLoader.Load(files, encoding);
        var scripts = new VfsScriptSource(files, encoding);
        var translations = new TranslationSession(files, scripts, encoding);
        translations.Select(options.Language);
        var warnings = new List<string>();
        int width = project?.Width ?? 800, height = project?.Height ?? 600;
        using var window = new PlayerWindow(width, height, options.Width > 0 ? options.Width : width, options.Height > 0 ? options.Height : height, options.Hidden);
        var fontCatalog = SystemFontCatalog.ScanSystem();
        using var fonts = new FontProvider(fontCatalog, translations.Package?.Manifest.Fonts);
        using var renderer = new PresentationRenderer(width, height, window.FramebufferWidth, window.FramebufferHeight, fonts);
        var media = new GameMediaCache(files, encoding.GameEncoding);
        media.ImageInvalidated = renderer.Invalidate;
        var text = new VmTextMeasurer(fonts, media, options.Font ?? translations.Package?.Manifest.Fonts.FirstOrDefault()) { OutputScale = renderer.Viewport.Scale };
        var audio = new MixerAudioHost(new AudioMixer(), options.SoundFont, options.VirtualTime || options.NoAudio);
        using var output = audio.VirtualClock ? null : new RaylibAudioOutput(audio.Mixer);
        var capture = new RendererScreenCapture { Renderer = renderer };
        using var vm = new LmVm(scripts, encoding: encoding, textMeasurer: text, audio: audio, screenCapture: capture) { Files = files };
        vm.AttachSaves(new(encoding, saveDirectory, files.GameDirectory));
        if (project is not null) vm.LoadProject(project);
        vm.Start(project?.InitialScript.Text ?? "ゲームメイン.lsb");
        if (options.LoadSlot is { } slot && !vm.LoadGame(slot)) throw new InvalidDataException($"Save slot {slot} is unavailable.");
        if (options.LoadSlot is not null) translations.Reload(vm);
        var presenter = new ScenePresenter(vm, media, text, fonts); capture.Presenter = presenter;
        var input = new SceneInput(vm, presenter) { ReadClipboard = Raylib.GetClipboardText_, WriteClipboard = Raylib.SetClipboardText };
        var localization = new LocalizationOverlay(translations, files, vm, fonts, text, fontCatalog, options.Font, options.LocalizationActions);
        media.Diagnostic = vm.ReportMissingResource;
        var pages = new Queue<(VmTraceEntry Entry, PresentationList Scene)>();
        var selections = new List<string>();
        vm.Diagnostics.Trace += entry =>
        {
            if (entry.Kind == "unimpl:resource") Console.Error.WriteLine($"Missing resource '{entry.Detail}' requested at {entry.Location}.");
            if (entry.Kind == "choice") selections.Add(entry.Detail);
            if (entry.Kind != "page" || vm.Scene.Find(entry.Sender ?? "") is not { } owner) return;
            var pageScene = presenter.Build(updateHits: false);
            if (pageScene.Items.OfType<TextItem>().Any(t => ReferenceEquals(t.Layout, text.Layout(owner)) && t.Layout.RevealCount > 0)) pages.Enqueue((entry, pageScene));
        };
        var captures = new List<GameCapture>();
        var clock = Stopwatch.StartNew(); long nextClick = options.AutoClickAfterMs; bool titleTaken = false, timedTaken = false; int pageCount = 0;
        var captureTimes = new Queue<long>(options.CaptureTimesMs.Order());
        FlipState? lastFlip = null;
        Raylib.SetTargetFPS(options.VirtualTime ? 0 : 60);
        renderer.Render(TimeSpan.Zero);
        for (int frame = 0; frame < options.Frames && !window.ShouldClose; frame++)
        {
            long now = options.VirtualTime ? (long)frame * options.FrameMs : clock.ElapsedMilliseconds;
            if (options.ExitMs > 0 && now > options.ExitMs) break;
            var actual = window.ReadInput();
            if (options.FrameDriver is null) localization.ApplyInput(input, actual, now);
            else localization.Update(LocalizationOverlay.EmptyInput, now);
            var scripted = new GameFrame(vm, presenter, input, now);
            options.FrameDriver?.Invoke(scripted);
            if (localization.BlocksGameInput) input.Suspend();
            if (options.AutoClick && !localization.BlocksGameInput && now >= nextClick) { input.AutoClick(); nextClick = now + options.ClickMs; }
            renderer.Resize(window.FramebufferWidth, window.FramebufferHeight); text.OutputScale = renderer.Viewport.Scale;
            vm.Update(now);
            var scene = localization.Compose(presenter.Build(), presenter);
            if (!localization.BlocksGameInput && presenter.EditCaret is { } caret) window.SetTextCaret(caret.Position, caret.Height);
            window.SetTextInput(localization.BlocksGameInput ? null : vm.FocusedControl);
            if (vm.Flip is { } flip && !ReferenceEquals(flip, lastFlip))
            {
                var transition = new TransitionSettings((FlipEffect)flip.Wipe, flip.Reverse, flip.Parameter0, flip.Parameter1, flip.DifferenceOnly,
                    flip.Wipe is >= 19 and <= 21 && flip.Source.Length > 0 ? media.TransitionMask(flip.Source) : null);
                renderer.TransitionTo(scene, transition, TimeSpan.FromMilliseconds(flip.DurationMs), TimeSpan.FromMilliseconds(flip.StartMs)); lastFlip = flip;
            }
            else renderer.SetScene(scene);
            renderer.Render(TimeSpan.FromMilliseconds(now));
            if (!titleTaken && presenter.ConfirmTarget() is { MenuIndex: >= 0 } && (vm.Flip?.Progress(now) ?? 1) >= 1)
            {
                Save("title", "title.png", ""); titleTaken = true;
            }
            while (pages.TryDequeue(out var page))
            {
                pageCount++; Save("page", $"page-{pageCount:D3}.png", page.Entry.Detail, page.Scene);
            }
            while (captureTimes.TryPeek(out var captureTime) && now >= captureTime)
            { captureTimes.Dequeue(); Save("timeline", $"timeline-{captureTime:D6}.png", ""); }
            if (!timedTaken && options.ScreenshotMs is { } when && now >= when)
            { Save("time", $"time-{when}.png", ""); timedTaken = true; if (options.ExitAfterPages == 0) break; }
            if (scripted.CaptureName is { } captureName) Save("script", Path.GetFileName(captureName) + ".png", "");
            if (scripted.Stop) break;
            if (options.ExitAfterPages > 0 && pageCount >= options.ExitAfterPages || vm.State is VmState.Faulted or VmState.Terminated or VmState.Completed) break;

            void Save(string kind, string filename, string value, PresentationList? snapshot = null)
            {
                string path = options.ScreenshotDirectory is null ? "" : Path.GetFullPath(Path.Combine(options.ScreenshotDirectory, filename));
                var capturedScene = snapshot ?? scene;
                var image = snapshot is null ? renderer.Capture() : renderer.CaptureScene(snapshot);
                var withoutText = renderer.CaptureScene(capturedScene with { Items = capturedScene.Items.Where(i => i is not TextItem).ToArray() });
                int textPixels = 0;
                for (int p = 0; p < image.Pixels.Length; p += 4)
                    if (!image.Pixels.AsSpan(p, 3).SequenceEqual(withoutText.Pixels.AsSpan(p, 3))) textPixels++;
                if (path.Length > 0)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var stream = File.Create(path); StandardImageCodec.WritePng(image, stream);
                }
                captures.Add(new(kind, path, now, value, capturedScene.Items.OfType<TextItem>().Sum(t => t.Layout.RevealCount), textPixels));
            }
        }
        warnings.AddRange(localization.Warnings);
        warnings.AddRange(translations.Report.Diagnostics.Select(w => w.ToString()));
        return new(vm.State, vm.Now, vm.InstructionCount, width, height, captures, selections, vm.Diagnostics.Errors.Select(e => e.Detail).ToArray(),
            warnings.Concat(vm.Diagnostics.Unimplemented.Select(i => i.Kind + ":" + i.Name)).Distinct(StringComparer.Ordinal).ToArray()) { LocalizationChanges = localization.Changes };
    }
}
