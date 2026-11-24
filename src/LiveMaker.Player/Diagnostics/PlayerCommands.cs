using System.Globalization;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Only constructed for interactive games. Effects run at the same frame boundary as VM inspection.</summary>
internal sealed class PlayerCommands(PlayerWindow window, PerformanceTitle title, LocalizationOverlay overlay, LmVm vm,
    PlaybackTuning tuning, string saveDirectory, Action<string> savePng) : IDebugPlayer
{
    public string Execute(CommandSpec cmd, string? arg, ConsoleLocale ui)
    {
        string? option = arg?.ToLowerInvariant();
        switch (cmd.Name)
        {
            case "perf":
                if (option is null or "next") title.NextPage();
                else title.Show(option switch { "0" or "off" => PerformancePage.Off, "1" => PerformancePage.Frames,
                    "2" => PerformancePage.Vm, "3" => PerformancePage.Runtime, _ => throw cmd.Invalid(ui) });
                return $"{ui[UiText.Perf]}: {(title.Page == PerformancePage.Off ? ui.State(false) : ((int)title.Page).ToString(CultureInfo.InvariantCulture))}";
            case "overlay": case "layout":
                if (option is not (null or "on" or "off")) throw cmd.Invalid(ui);
                bool menu = cmd.Name == "overlay";
                overlay.ApplyAction(menu ? "menu" : "layout", option);
                return $"{ui[menu ? UiText.Overlay : UiText.Layout]}: {ui.State(menu ? overlay.Visible : overlay.DebugLayout)}";
            case "language":
                switch (option)
                {
                    case "list": return string.Join('\n', overlay.Languages.Select(l => $"{l.Language} · {l.DisplayName}").Prepend("original"));
                    case "next": case "prev": overlay.ApplyAction("language", overlay.NextLanguage(option == "next" ? 1 : -1)); break;
                    case "original": overlay.ApplyAction("language"); break;
                    case null: break;
                    default:
                        var language = overlay.Languages.FirstOrDefault(l => l.Language.Equals(arg, StringComparison.OrdinalIgnoreCase));
                        if (language is null) throw new FormatException(ui.Format(UiText.LanguageMissing, arg!));
                        overlay.ApplyAction("language", language.Language); break;
                }
                return $"{ui[UiText.GameLanguage]}: {overlay.Language ?? "original"}";
            case "font":
                switch (option)
                {
                    case "pick": return ui[overlay.OpenFontPicker() ? UiText.FontOpened : UiText.FontPicker];
                    case "cancel": overlay.CloseFontPicker(); return ui[UiText.FontClosed];
                    case "list": return string.Join('\n', overlay.FontChoices().Select(f => f ?? "default"));
                    case "next": case "prev": overlay.ApplyAction("font", overlay.NextFont(option == "next" ? 1 : -1)); break;
                    case "default": overlay.ApplyAction("font"); break;
                    case null: break;
                    default:
                        if (!overlay.HasFont(arg!)) throw new FormatException(ui.Format(UiText.FontMissing, arg!));
                        overlay.ApplyAction("font", arg); break;
                }
                return $"{ui[UiText.Font]}: {overlay.FontOverride ?? ui[UiText.DefaultFont]}";
            case "reload": overlay.ApplyAction("reload"); return ui[UiText.Reloaded];
            case "full":
                window.SetFullscreen(option switch { null => !window.Fullscreen, "on" => true, "off" => false, _ => throw cmd.Invalid(ui) });
                SyncFullscreen(); return $"{ui[UiText.Fullscreen]}: {ui.State(window.Fullscreen)}";
            case "scale":
                if (option is "+" or "-") window.StepScale(option == "+" ? 1 : -1);
                else if (arg is not null)
                {
                    if (!double.TryParse(arg, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double scale) || !WindowSizing.Scales.Contains(scale)) throw cmd.Invalid(ui);
                    window.SetScale(scale);
                }
                if (arg is not null) SyncFullscreen();
                return $"{ui[UiText.Scale]}: {WindowCaption.ScaleLabel(window.Viewport.Scale)}";
            case "shot":
                if (arg is not null && !string.Equals(Path.GetExtension(arg), ".png", StringComparison.OrdinalIgnoreCase)) throw cmd.Invalid(ui);
                string path = Path.GetFullPath(arg ?? Path.Combine(saveDirectory, "screenshots", $"shot-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{++shotNumber}.png"));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!); savePng(path); return ui.Format(UiText.Shot, path);
            case "quit": window.RequestClose(); return ui[UiText.Closing];
            default: return tuning.Execute(cmd, arg, ui);
        }
        void SyncFullscreen() => vm.Expressions.Resolve("@FullScr")!.Set(window.Fullscreen);
    }
    private int shotNumber;
    private int actualFps, frames;
    private long? sampleStart;
    private string[]? fontFamilies;

    internal void CountFrame()
    {
        long now = Environment.TickCount64;
        if (sampleStart is not { } start) { sampleStart = now; return; }
        frames++;
        if (now - start < 500) return;
        actualFps = (int)Math.Round(frames * 1000.0 / (now - start));
        frames = 0; sampleStart = now;
    }

    public DebugPlayerStatus Status() => new(window.Fullscreen, window.Viewport.Scale, tuning.Speed, tuning.FrameCap, tuning.Vsync,
        title.Page, overlay.Visible, overlay.DebugLayout, overlay.Language,
        overlay.Languages.FirstOrDefault(l => l.Language.Equals(overlay.Language, StringComparison.OrdinalIgnoreCase))?.DisplayName,
        [.. overlay.Languages], overlay.FontOverride, actualFps, saveDirectory);

    public IEnumerable<string> Candidates(string command) => command switch
    {
        "language" => overlay.Languages.Select(l => l.Language),
        "font" => fontFamilies ??= OperatingSystem.IsWindows() ? Win32ConsoleFontNames.EnglishFamilies().Where(overlay.HasFont).ToArray()
            : overlay.FontChoices().OfType<string>().ToArray(),
        _ => []
    };
}

internal sealed class PlaybackTuning(PlaybackClock clock, Action<int> limitFrames, Action<bool> syncFrames, Action<int, bool, double> updateTitle)
{
    private int fps = 60;
    private bool vsync;
    internal int FrameCap => fps;
    internal bool Vsync => vsync;
    internal double Speed => clock.Speed;

    public string Execute(CommandSpec cmd, string? arg, ConsoleLocale ui)
    {
        string? option = arg?.ToLowerInvariant();
        switch (cmd.Name)
        {
            case "fps":
                if (option is not null)
                {
                    int value = option == "unlimited" ? 0 : int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out int cap) && cap is >= 15 and <= 360 ? cap : throw cmd.Invalid(ui);
                    limitFrames(value); fps = value; Changed();
                }
                return $"{ui[UiText.Fps]}: {(fps == 0 ? "unlimited" : fps.ToString(CultureInfo.InvariantCulture))}";
            case "vsync":
                if (option is not null)
                {
                    bool value = option switch { "on" => true, "off" => false, _ => throw cmd.Invalid(ui) };
                    syncFrames(value); vsync = value; Changed();
                }
                return $"{ui[UiText.Vsync]}: {ui.State(vsync)}";
            case "speed":
                if (option is not null)
                {
                    if (!double.TryParse(option, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double rate) || !PlaybackClock.Supports(rate)) throw cmd.Invalid(ui);
                    clock.Speed = rate; Changed();
                }
                return string.Create(CultureInfo.InvariantCulture, $"{ui[UiText.Speed]}: {clock.Speed}×");
            default: throw cmd.Invalid(ui);
        }
        void Changed() => updateTitle(fps, vsync, clock.Speed);
    }
}
