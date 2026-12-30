using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LiveMaker.Player.Diagnostics;

public enum UiThemeMode { Auto, Light, Dark }

/// <summary>Publish one immutable choice and probe result to all window threads. Notifications
/// only wake message pumps; HWNDs and GDI objects stay on the threads that own them.</summary>
internal static class UiTheme
{
    private sealed record State(UiThemeMode Mode, bool SystemDark, bool HighContrast, long Version)
    {
        internal bool Dark => !HighContrast && (Mode == UiThemeMode.Dark || Mode == UiThemeMode.Auto && SystemDark);
    }

    private static readonly Lock Gate = new();
    private static long version = 1;
    private static volatile State current = new(UiThemeMode.Auto, SystemDark(), HighContrast(), version);
    internal static Func<bool>? SystemDarkProbeOverride { get; set; }
    internal static Func<bool>? HighContrastOverride { get; set; }
    internal static event Action? Changed;
    internal static UiThemeMode Mode => current.Mode;
    internal static bool IsDark => current.Dark;
    internal static bool IsHighContrast => current.HighContrast;
    internal static long Version => current.Version;

    internal static UiThemeMode? Parse(string? name) => name?.ToLowerInvariant() switch
    {
        "auto" => UiThemeMode.Auto, "light" => UiThemeMode.Light, "dark" => UiThemeMode.Dark, _ => null
    };
    internal static UiText Name(UiThemeMode mode) => mode switch
    {
        UiThemeMode.Light => UiText.ThemeNameLight, UiThemeMode.Dark => UiText.ThemeNameDark, _ => UiText.ThemeNameAuto
    };

    internal static void Set(UiThemeMode mode) => Update(mode);
    internal static void Refresh() => Update(null);
    private static void Update(UiThemeMode? requested)
    {
        lock (Gate)
        {
            var old = current;
            var mode = requested ?? old.Mode;
            bool system = SystemDark(), contrast = HighContrast();
            if (mode == old.Mode && system == old.SystemDark && contrast == old.HighContrast) return;
            current = new(mode, system, contrast, Interlocked.Increment(ref version));
        }
        Changed?.Invoke();
    }

    private static bool SystemDark()
    {
        if (SystemDarkProbeOverride is { } probe) return probe();
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static bool HighContrast()
    {
        if (HighContrastOverride is { } probe) return probe();
        if (!OperatingSystem.IsWindows()) return false;
        var info = new ContrastInfo { Size = Marshal.SizeOf<ContrastInfo>() };
        return SystemParametersInfoW(0x42, info.Size, ref info, 0) && (info.Flags & 1) != 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct ContrastInfo { public int Size, Flags; public nint Scheme; }
    [DllImport("user32")] private static extern bool SystemParametersInfoW(uint action, int size, ref ContrastInfo info, uint flags);
}
