using System.Diagnostics;
using System.Globalization;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Diagnostics;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Called only by the game-thread consumer. Reading other diagnostics does not advance the
/// cache command's counter baseline, and changing one budget does not save the other three.</summary>
internal sealed class PerformanceCommands(PerformanceSettings settings, PerformanceRecording recording, Func<Dictionary<string, CacheStatistics>> stats,
    Action<CacheBudgets> applyBudgets, Func<double> scale, bool explicitSize, Action restore, AudioMixer? mixer = null)
{
    private Dictionary<string, CacheStatistics>? previous;
    internal CacheBudgets Budgets => settings.Budgets;
    internal int IdleSeconds => settings.IdleSeconds.Value;
    internal bool MemorySaver => settings.MemorySaver.Value;
    internal int MasterVolume => mixer?.MasterVolume ?? settings.MasterVolume.Value;
    internal bool Muted => mixer?.Muted ?? settings.Muted.Value;
    internal void Rebind(AudioMixer next) => mixer = next;
    internal void SetAudio(int volume, bool muted)
    {
        volume = Math.Clamp(volume, 0, 100);
        int previousVolume = MasterVolume; bool previousMuted = Muted;
        mixer?.SetMasterAudio(volume, muted);
        if (previousVolume != volume) settings.MasterVolume.Set(volume);
        if (previousMuted != muted) settings.Muted.Set(muted);
        settings.SaveGlobal();
    }
    internal CacheDialogSnapshot Snapshot()
    {
        var current = stats();
        return new(Budgets, IdleSeconds, [current["images"], current["textures"], current["audio"], current["fontAtlases"]]);
    }
    internal int? RecordingLeft => recording.Remaining;
    internal string Execute(CommandSpec cmd, string? option, string? operand, ConsoleLocale ui)
    {
        switch (cmd.Name)
        {
            case "gc": return Collect(ui);
            case "memsaver":
                if (option is not null)
                    settings.SaveGlobal(memorySaver: option switch { "on" => true, "off" => false, _ => throw cmd.Invalid(ui) });
                return $"{ui[UiText.MemSaverName]}: {settings.MemorySaverState(ui)}";
            case "mute":
                bool nextMuted = option switch { null => !Muted, "on" => true, "off" => false, _ => throw cmd.Invalid(ui) };
                SetAudio(MasterVolume, nextMuted);
                return ui.Format(UiText.AudioMuteStatus, ui.State(nextMuted), MasterVolume);
            case "volume":
                return AudioVolume(cmd, option, ui);
            case "perf" when option == "record":
                if (string.Equals(operand, "stop", StringComparison.OrdinalIgnoreCase)) return recording.Stop(ui);
                int seconds = operand is null ? 30 : int.TryParse(operand, NumberStyles.None, CultureInfo.InvariantCulture, out int duration) && duration is >= 5 and <= 600 ? duration : throw cmd.Invalid(ui);
                return recording.Start(seconds, ui);
            case "settings" when operand is null && option is null or "reset":
                if (option == "reset") { settings.Reset(); applyBudgets(settings.Budgets); mixer?.SetMasterAudio(100, false); restore(); }
                return settings.Describe(ui, scale(), explicitSize);
            case "cache":
                if (option is null && operand is null)
                {
                    var current = stats(); string table = Table(ui, Budgets, IdleSeconds, current, previous); previous = current; return table;
                }
                if (option == "idle")
                {
                    int idle = string.Equals(operand, "off", StringComparison.OrdinalIgnoreCase) ? 0 :
                        int.TryParse(operand, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && CacheLifetime.ValidIdleSeconds(n) ? n : throw cmd.Invalid(ui);
                    settings.IdleSeconds.Set(idle);
                }
                else if (operand is null)
                {
                    var b = option == "default" ? CacheBudgets.Default : int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out int tier) ? CacheBudgets.ForTier(tier) : null;
                    if (b is null) throw cmd.Invalid(ui);
                    settings.Image.Set(b.Image); settings.Texture.Set(b.Texture); settings.Audio.Set(b.Audio); settings.Atlas.Set(b.Atlas);
                    if (option == "default") settings.IdleSeconds.Set(CacheLifetime.DefaultIdleSeconds);
                }
                else
                {
                    var field = option switch { "image" => settings.Image, "texture" => settings.Texture, "audio" => settings.Audio, "atlas" => settings.Atlas, _ => throw cmd.Invalid(ui) };
                    if (!int.TryParse(operand, NumberStyles.None, CultureInfo.InvariantCulture, out int mb) || mb is < 0 or > 4096) throw cmd.Invalid(ui);
                    field.Set(mb * CacheBudgets.MiB);
                }
                var budgets = settings.Budgets; applyBudgets(budgets); settings.SaveGlobal();
                return option == "idle" ? ui.Format(UiText.CacheIdleReply, CacheBudgets.IdleLabel(ui, IdleSeconds))
                    : ui.Format(UiText.PsPreset, CacheBudgets.Label(ui, budgets.Tier));
            default: throw cmd.Invalid(ui);
        }
    }

    private string AudioVolume(CommandSpec cmd, string? option, ConsoleLocale ui)
    {
        if (option is null)
            return Muted ? ui.Format(UiText.AudioMuteStatus, ui.State(true), MasterVolume) : ui.Format(UiText.AudioVolumeStatus, MasterVolume);
        int volume;
        bool muted = Muted;
        if (option.Equals("reset", StringComparison.OrdinalIgnoreCase)) { volume = 100; muted = false; }
        else if (option.Length > 1 && option[0] is '+' or '-' && long.TryParse(option[1..], NumberStyles.None, CultureInfo.InvariantCulture, out long delta))
        {
            delta = Math.Min(delta, 100L);
            volume = option[0] == '+' ? Math.Min(100, MasterVolume + (int)delta) : Math.Max(0, MasterVolume - (int)delta);
        }
        else if (int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out int absolute) && absolute is >= 0 and <= 100)
            volume = absolute;
        else throw cmd.Invalid(ui);
        if (volume > 0) muted = false;
        SetAudio(volume, muted);
        return ui.Format(UiText.AudioVolumeStatus, volume);
    }

    private static string Collect(ConsoleLocale ui)
    {
        using var process = Process.GetCurrentProcess();
        var before = Memory();
        long start = Stopwatch.GetTimestamp();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var after = Memory();
        return ui.Format(UiText.GcResult, elapsed, before.Heap, after.Heap, before.Committed, after.Committed,
            before.WorkingSet, after.WorkingSet, before.Private, after.Private);

        (double Heap, double Committed, double WorkingSet, double Private) Memory()
        {
            process.Refresh();
            var gc = GC.GetGCMemoryInfo();
            const double mib = CacheBudgets.MiB;
            return (gc.HeapSizeBytes / mib, gc.TotalCommittedBytes / mib, process.WorkingSet64 / mib, process.PrivateMemorySize64 / mib);
        }
    }

    internal static string Table(ConsoleLocale ui, CacheBudgets budgets, int idleSeconds, IReadOnlyDictionary<string, CacheStatistics> current, IReadOnlyDictionary<string, CacheStatistics>? previous)
    {
        List<string[]> rows = [[ui[UiText.PsCache], ui[UiText.PsCurrent], ui[UiText.PsPinned], ui[UiText.PsBudget], ui[UiText.PsDeltas]]];
        Add("images", UiText.PsImage); Add("textures", UiText.PsTexture); Add("audio", UiText.PsAudio); Add("fontAtlases", UiText.PsAtlas);
        int[] widths = [.. Enumerable.Range(0, 4).Select(i => rows.Max(r => Width(r[i])))];
        string fonts = current.GetValueOrDefault("fontFaces")?.FontStorage is { } f ? "\n" + ui.Format(UiText.PsFontStorage,
            Bytes(f.MappedBytes), f.ResidentMappedBytes is long ws ? Bytes(ws) : "—", Bytes(f.ManagedBytes)) : "";
        return string.Join('\n', rows.Select(r => string.Join("  ", r.Select(Align))))
            + fonts
            + "\n" + ui.Format(UiText.PsPreset, CacheBudgets.Label(ui, budgets.Tier, annotations: budgets.Tier == CacheBudgets.DefaultTier))
            + " · " + ui.Format(UiText.CacheIdleReply, CacheBudgets.IdleLabel(ui, idleSeconds)) + "\n" + ui[UiText.PsCacheNote];

        string Align(string cell, int i)
        {
            if (i == 4) return cell;
            string pad = new(' ', widths[i] - Width(cell)); return i == 0 ? cell + pad : pad + cell;
        }

        void Add(string key, UiText label)
        {
            var s = current[key]; var old = previous?.GetValueOrDefault(key);
            rows.Add([ui[label], Bytes(s.Bytes), key == "fontAtlases" ? "—" : Bytes(s.PinnedBytes), PerformanceSettings.MiBLabel(s.BudgetBytes),
                string.Create(CultureInfo.InvariantCulture, $"{s.Hits - (old?.Hits ?? 0):N0} / {s.Misses - (old?.Misses ?? 0):N0} / {s.Evictions - (old?.Evictions ?? 0):N0}")]);
        }
        static int Width(string s) => s.Sum(c => c >= '\u2e80' ? 2 : 1); // CJK labels occupy two monospace cells.
        static string Bytes(long b) => string.Create(CultureInfo.InvariantCulture, $"{b / (double)CacheBudgets.MiB:F1} MiB");
    }
}
