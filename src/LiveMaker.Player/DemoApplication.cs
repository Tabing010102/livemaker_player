using System.Globalization;
using System.Numerics;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Host;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Text;
using LiveMaker.Player.Audio;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;
using Raylib_cs;

namespace LiveMaker.Player;

public static class DemoApplication
{
    public static int Run(string[] args, PlayerLog? log = null)
    {
        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal))
        {
            Console.WriteLine("""
                LiveMaker media demo (automatically exits after --frames, default 180)
                --demo [--hidden] [--frames N] [--screenshot output.png]
                [--image file.gal|png|jpg]... [--audio file.ogg|wav|mid]...
                [--soundfont file.sf2] [--font "MS Gothic"] [--effect Fade|White|Black|Flash|None]
                [--logical-width 640] [--logical-height 360] [--width 960] [--height 640]
                [--no-audio]
                SoundFont also reads LM_SOUNDFONT. Type text to exercise the Unicode/IME bridge.
                """);
            return 0;
        }
        try { using var rayLog = log is null ? null : new RaylibLog(log); return Execute(args); }
        catch (Exception exception) { Console.Error.WriteLine(exception.Message); return 1; }
    }

    internal static Action? ConfigureAudio(AudioMixer mixer, bool hidden, bool noAudio, string? root = null)
    {
        if (hidden || noAudio) return null;
        var settings = new PerformanceSettings(new("demo"), root ?? PlayerDataPaths.Root, null, Console.Error.WriteLine, Console.Error.WriteLine, root);
        settings.MasterAudio.Rebind(mixer);
        return settings.MasterAudio.ToggleMute;
    }

    private static int Execute(string[] args)
    {
        var images = new List<RgbaImage>(); var audioPaths = new List<string>();
        bool hidden = false, noAudio = false;
        int frames = 180, logicalWidth = 640, logicalHeight = 360, width = 960, height = 640;
        string? screenshot = null, soundFont = Environment.GetEnvironmentVariable("LM_SOUNDFONT");
        string family = "MS Gothic";
        FlipEffect effect = FlipEffect.Fade;
        for (int i = 0; i < args.Length; i++)
        {
            string Value() => ++i < args.Length ? args[i] : throw new ArgumentException("Missing option value.");
            int Number() => int.Parse(Value(), NumberStyles.Integer, CultureInfo.InvariantCulture);
            switch (args[i])
            {
                case "--demo": break;
                case "--hidden": hidden = true; break;
                case "--no-audio": noAudio = true; break;
                case "--frames": frames = Number(); break;
                case "--logical-width": logicalWidth = Number(); break;
                case "--logical-height": logicalHeight = Number(); break;
                case "--width": width = Number(); break;
                case "--height": height = Number(); break;
                case "--font": family = Value(); break;
                case "--soundfont": soundFont = Value(); break;
                case "--screenshot": screenshot = Value(); break;
                case "--effect": effect = Enum.Parse<FlipEffect>(Value(), ignoreCase: true); break;
                case "--audio": audioPaths.Add(Value()); break;
                case "--image":
                    byte[] bytes = File.ReadAllBytes(Value());
                    images.Add(bytes.AsSpan().StartsWith("Gale"u8) ? GalDecoder.Decode(bytes).Frames[0].Composite : StandardImageCodec.Decode(bytes)); break;
                default: throw new ArgumentException($"Unknown option: {args[i]}");
            }
        }
        if (frames <= 0 || frames > 36000) throw new ArgumentOutOfRangeException(nameof(frames), "Frame limit must be 1..36000.");
        var clips = audioPaths.Select(p => AudioDecoder.Decode(File.ReadAllBytes(p), soundFont)).ToArray();
        using var window = new PlayerWindow(logicalWidth, logicalHeight, width, height, hidden);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(logicalWidth, logicalHeight, window.FramebufferWidth, window.FramebufferHeight, fonts);
        using var mixer = new AudioMixer();
        window.ToggleMute = ConfigureAudio(mixer, hidden, noAudio);
        using var output = noAudio || clips.Length == 0 ? null : new RaylibAudioOutput(mixer);
        for (int i = 0; i < clips.Length; i++) mixer.Play($"demo-{i}", clips[i], new(true, .5f / clips.Length, TimeSpan.FromMilliseconds(250)));
        Raylib.SetTargetFPS(60);
        renderer.SetScene(new([]) { Background = new(15, 22, 35) }); renderer.Render(TimeSpan.Zero);
        string entered = "";
        int rendered = 0;
        TextLayoutResult? textLayout = null;
        string lastText = "";
        for (int frame = 0; frame < frames && !window.ShouldClose; frame++)
        {
            var input = window.FilterMuteShortcut(window.ReadInput()).Input;
            if (input.PressedKeys.Contains((int)KeyboardKey.Escape)) break;
            entered += string.Concat(input.Text.Where(ch => !char.IsControl(ch)));
            string inputText = entered + input.Composition;
            bool resize = window.FramebufferWidth != renderer.OutputWidth || window.FramebufferHeight != renderer.OutputHeight;
            if (resize) renderer.Resize(window.FramebufferWidth, window.FramebufferHeight);
            if (textLayout is null || resize || inputText != lastText)
            {
                var style = new TextStyle { FontFamily = family, Size = 26, OutlineWidth = 1, ShadowOffset = new(1, 2) };
                textLayout = new TextLayout(fonts).Layout([
                    new TextRun("日本語", style) { Ruby = "にほんご" }, new TextRun("と中文 / LiveMaker 3", style),
                    new ControlFragment(TextControl.Line),
                    new TextRun("你好，世界！ Unicode 字体与文字输入 " + inputText, style with { FontFamily = "Microsoft YaHei", Color = new(160, 245, 195) })
                ], new(logicalWidth - 40, LineSpacing: 4, OutputScale: renderer.Viewport.Scale));
                lastText = inputText;
            }
            var items = new List<PresentationItem>();
            for (int i = 0; i < images.Count; i++)
            {
                float availableWidth = images.Count == 1 ? logicalWidth : logicalWidth / 2f;
                float scale = Math.Min(availableWidth / images[i].Width, (logicalHeight - 110f) / images[i].Height);
                items.Add(new SpriteItem(images[i], new(i % 2 * logicalWidth / 2f, i / 2 * 40, images[i].Width * scale, images[i].Height * scale)));
            }
            if (images.Count == 0)
            {
                items.Add(new SolidItem(new(30, 30, 180, 100), new(200, 100, 50)) { Alpha = 128, Brightness = .7f });
                items.Add(new SolidItem(new(140, 70, 180, 100), new(40, 100, 150)) { Alpha = 460 });
            }
            items.Add(new SolidItem(new(10, logicalHeight - 115, logicalWidth - 20, 105), new(12, 18, 30)) { Alpha = 220 });
            items.Add(new TextItem(textLayout, new(20, logicalHeight - 108), frame / 1.5f + 1));
            var scene = new PresentationList(items) { Background = new(35, 50, 70) };
            if (frame == 0) renderer.TransitionTo(scene, effect, TimeSpan.FromSeconds(1), TimeSpan.Zero);
            else renderer.SetScene(scene);
            renderer.Render(TimeSpan.FromSeconds(frame / 60.0)); rendered++;
            window.SetTextCaret(new Vector2(20, logicalHeight - 108) + textLayout.GetCursor(textLayout.RevealCount), 26);
        }
        if (screenshot is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(screenshot))!);
            renderer.SavePng(screenshot);
            var reloaded = StandardImageCodec.Decode(File.ReadAllBytes(screenshot));
            if (!reloaded.Pixels.AsSpan().SequenceEqual(renderer.Capture().Pixels)) throw new InvalidDataException("Screenshot roundtrip mismatch.");
        }
        Console.WriteLine($"Rendered {rendered} frames, {images.Count} images, {clips.Length} audio clips; output {renderer.OutputWidth}x{renderer.OutputHeight}.");
        for (int i = 0; i < clips.Length; i++) Console.WriteLine($"Audio {i}: {mixer.GetState($"demo-{i}")}");
        return 0;
    }
}
