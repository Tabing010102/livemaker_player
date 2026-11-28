using System.Diagnostics;
using LiveMaker.Core.Archive;
using MeltySynth;

namespace LiveMaker.Media.Audio;

public sealed record MidiBankOptions(string Mode = "auto", string? SoundFont = null, string? PlayerDirectory = null, string? GameDirectory = null);
public sealed record MidiBankCandidate(string Path, string Source);
public sealed record MidiBankResult(SoundFont? Font, string? Path, string Source, double LoadMilliseconds, DlsConversionInfo? Dls = null);

/// <summary>Ordered bank discovery. System banks and converted bytes never leave memory.</summary>
public static class MidiBank
{
    public static string? SystemDlsPath => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers", "gm.dls")
        : OperatingSystem.IsMacOS() ? "/System/Library/Components/CoreAudio.component/Contents/Resources/gs_instruments.dls" : null;

    /// <summary>Overlap a likely bank load with window startup. A MIDI with an unexpected name can still request the bank once.</summary>
    public static Lazy<SoundFont?> ForGame(MidiBankOptions options, GameFileSystem files, Action<string>? log = null, Action<string>? warning = null)
        => Prepare(() => Load(options, log, warning).Font, ShouldPrewarm(options, files));

    internal static bool ShouldPrewarm(MidiBankOptions options, GameFileSystem files)
    {
        // Preserve explicit SF2/selected bank startup and the immediate --midi-bank none diagnostic.
        if (options.Mode is not ("auto" or "system") || options.Mode == "auto" && !string.IsNullOrWhiteSpace(options.SoundFont)) return true;
        return files.AnyResourcePath(path => path.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".midi", StringComparison.OrdinalIgnoreCase));
    }

    internal static Lazy<SoundFont?> Prepare(Func<SoundFont?> load, bool prewarm) => prewarm ? new(Task.Run(load).GetAwaiter().GetResult) : new(load);

    public static IReadOnlyList<MidiBankCandidate> Candidates(MidiBankOptions options, string? systemPath = null)
    {
        var result = new List<MidiBankCandidate>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        void Add(string? path, string source)
        {
            if (!string.IsNullOrWhiteSpace(path) && seen.Add(Path.GetFullPath(path))) result.Add(new(Path.GetFullPath(path), source));
        }
        if (options.Mode == "none") return result;
        if (options.Mode is not ("auto" or "system")) { Add(options.Mode, "selected"); return result; }
        if (options.Mode == "auto")
        {
            Add(options.SoundFont, "explicit-sf2");
            foreach (string? directory in new[] { options.PlayerDirectory is { } p ? Path.Combine(p, "soundfonts") : null,
                options.GameDirectory is { } g ? Path.Combine(g, "soundfonts") : null, options.GameDirectory })
            {
                if (directory is null || !Directory.Exists(directory)) continue;
                foreach (string path in Directory.EnumerateFiles(directory).Where(p => Path.GetExtension(p).Equals(".sf2", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
                    Add(path, "discovered-sf2");
            }
        }
        Add(systemPath ?? SystemDlsPath, "system-dls");
        return result;
    }

    public static MidiBankResult Load(MidiBankOptions options, Action<string>? log = null, Action<string>? warning = null)
    {
        warning ??= log;
        long started = Stopwatch.GetTimestamp();
        foreach (var candidate in Candidates(options))
        {
            try
            {
                using var input = File.OpenRead(candidate.Path);
                DlsConversionInfo? dls = null;
                var font = Path.GetExtension(candidate.Path).Equals(".dls", StringComparison.OrdinalIgnoreCase)
                    ? DlsSoundFont.Load(input, out dls) : new SoundFont(input);
                var result = new MidiBankResult(font, candidate.Path, candidate.Source, Stopwatch.GetElapsedTime(started).TotalMilliseconds, dls);
                log?.Invoke(FormattableString.Invariant($"MIDI bank: {candidate.Source} '{candidate.Path}' ({result.LoadMilliseconds:F1} ms; effects={(dls is null ? "SF2 default" : "dry")})."));
                if (dls is not null) log?.Invoke($"MIDI DLS: {dls.Instruments.Count} instruments, {dls.Regions} regions, {dls.Waves} waves; private in-memory SF2 {dls.SoundFontBytes} bytes. {string.Join(' ', dls.Approximations)}");
                return result;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or OverflowException)
            { warning?.Invoke($"MIDI bank unavailable: '{candidate.Path}': {ex.Message}"); }
        }
        if (options.Mode == "none") log?.Invoke("MIDI is silent: bank source disabled (--midi-bank none); playback clock remains active.");
        else warning?.Invoke("MIDI is silent: no usable bank. Set --soundfont FILE.sf2 / LM_SOUNDFONT or install soundfonts/*.sf2. Playback clock remains active.");
        return new(null, null, "none", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }
}
