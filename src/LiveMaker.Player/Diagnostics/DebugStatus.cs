using System.Collections.Immutable;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Diagnostics;

/// <summary>Between-frame snapshot; all members (including nested language entries) are immutable.</summary>
public sealed record DebugStatus(VmState State, ScriptLocation? Location, DebugPlayerStatus? Player, LogView View,
    LogLevel FileLevel, LogLevel? RayLevel, bool Trace, string InterfaceLanguage, bool CanInspect, string? LogPath, bool WaitingForInput = false);

public sealed record DebugPlayerStatus(bool Fullscreen, double Scale, double Speed, int FrameCap, bool Vsync, PerformancePage Perf,
    bool Overlay, bool Layout, string? Language, string? LanguageName, ImmutableArray<AvailableLanguage> Languages,
    string? Font, int ActualFps, string SaveDirectory);

/// <summary>Interactive game-thread operations. A headless command session needs none of these.</summary>
internal interface IDebugPlayer
{
    DebugPlayerStatus Status();
    IEnumerable<string> Candidates(string command);
    string Execute(CommandSpec command, string? argument, ConsoleLocale ui);
}
