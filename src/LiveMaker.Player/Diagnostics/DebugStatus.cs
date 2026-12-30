using System.Collections.Immutable;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Player.Shell;
using LiveMaker.Player.Control;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Between-frame snapshot; all members (including nested language entries) are immutable.</summary>
public sealed record DebugStatus(VmState State, ScriptLocation? Location, DebugPlayerStatus? Player, LogView View,
    LogLevel FileLevel, LogLevel? RayLevel, bool Trace, string InterfaceLanguage, bool CanInspect, string? LogPath, bool WaitingForInput = false,
    AgentControlSnapshot? Agent = null, UiThemeMode Theme = UiThemeMode.Auto);

public sealed record DebugPlayerStatus(bool Fullscreen, double Scale, double Speed, int FrameCap, bool Vsync, PerformancePage Perf,
    bool Overlay, bool Layout, string? Language, string? LanguageName, ImmutableArray<AvailableLanguage> Languages,
    string? Font, int ActualFps, string SaveDirectory)
{
    internal bool SpeedIsMax { get; init; }
    internal double? ActualSpeed { get; init; }
    internal bool SpeedStationary { get; init; }
    internal string? GameDirectory { get; init; }
    internal string DataDirectory { get; init; } = "";
    internal int FontScale { get; init; } = 100;
    internal ImmutableArray<RecentGame> Recent { get; init; } = [];
    internal bool MinimizedCap { get; init; }
    internal bool MemorySaver { get; init; }
    internal CacheBudgets Budgets { get; init; } = CacheBudgets.Default;
    internal int IdleSeconds { get; init; } = CacheLifetime.DefaultIdleSeconds;
    internal int? RecordingLeft { get; init; }
    internal ImmutableArray<AssetPackMount> AssetPacks { get; init; } = [];
    internal int MasterVolume { get; init; } = 100;
    internal bool Muted { get; init; }
    internal long AudioVersion { get; init; }
}

/// <summary>Interactive game-thread operations. A headless command session needs none of these.</summary>
internal interface IDebugPlayer
{
    DebugPlayerStatus Status();
    CacheDialogSnapshot? CacheSnapshot() => null;
    IEnumerable<string> Candidates(string command);
    string Execute(CommandSpec command, string? argument, ConsoleLocale ui, string? operand = null);
}
