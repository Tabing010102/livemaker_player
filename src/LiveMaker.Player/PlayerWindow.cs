using System.Numerics;
using System.Text;
using LiveMaker.Player.Input;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Shell;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using Raylib_cs;

namespace LiveMaker.Player;

public sealed record PlayerInput(Vector2 Mouse, bool MouseInside, bool LeftPressed, bool LeftReleased, bool RightPressed,
    float Wheel, IReadOnlyList<int> PressedKeys, IReadOnlyList<int> ReleasedKeys, IReadOnlyList<int> DownKeys, string Text, string Composition, int CompositionCursor,
    bool RightDown = false, bool RightReleased = false);

public sealed class PlayerWindow : IDisposable
{
    private static readonly KeyboardKey[] PolledKeys = Enum.GetValues<KeyboardKey>().Distinct().ToArray();
    private readonly Win32TextInput? textInput;
    private readonly Win32Cursor? cursor;
    private readonly HashSet<string> failedCursors = new(StringComparer.OrdinalIgnoreCase);
    private double scale = 1;
    internal Action<double>? ScaleSelected { get; set; }
    internal double SelectedScale => scale;
    private bool disposed;
    private long themeVersion;
    internal void RefreshTheme()
    {
        if (!OperatingSystem.IsWindows() || themeVersion == UiTheme.Version) return;
        themeVersion = UiTheme.Version;
        Win32Theme.ApplyFrame(Handle);
    }
    internal Action? ToggleMute { get; set; }
    internal Action? RestartGame { get; set; }
    private bool swallowMute, swallowRestart;
    public int LogicalWidth { get; private set; }
    public int LogicalHeight { get; private set; }
    internal void SetLogicalSize(int width, int height)
    {
        (LogicalWidth, LogicalHeight) = (width, height);
        repaintRequested = true;
    }
    public int FramebufferWidth => Math.Max(1, Raylib.GetRenderWidth());
    public int FramebufferHeight => Math.Max(1, Raylib.GetRenderHeight());
    public Viewport Viewport => Viewport.Fit(LogicalWidth, LogicalHeight, FramebufferWidth, FramebufferHeight);
    private bool closeRequested;
    private bool repaintRequested = true;
    private Vector2 previousMouse;
    private (int Width, int Height, int RenderWidth, int RenderHeight, bool Minimized, bool Hidden) lastSurface;
    internal bool TakeRepaintRequested()
    {
        // Together with the logical size these dimensions determine both viewports in Present.
        var surface = (Raylib.GetScreenWidth(), Raylib.GetScreenHeight(), FramebufferWidth, FramebufferHeight,
            (bool)Raylib.IsWindowMinimized(), (bool)Raylib.IsWindowHidden());
        bool repaint = repaintRequested || surface != lastSurface;
        lastSurface = surface;
        repaintRequested = false;
        return repaint;
    }
    public bool ShouldClose => closeRequested || Raylib.WindowShouldClose();
    internal void RequestClose() => closeRequested = true;
    public bool Focused => Raylib.IsWindowFocused();
    internal bool Composing => OperatingSystem.IsWindows() && textInput is { } ime && (ime.Composing || ime.Composition.Length > 0);
    internal Dictionary<string, bool> CaptureIme() => OperatingSystem.IsWindows() ? textInput?.CaptureModes() ?? [] : [];
    internal void RestoreIme(Dictionary<string, bool> modes, SceneObject? focused)
    { if (OperatingSystem.IsWindows()) { textInput?.RestoreModes(modes); SetTextInput(focused); } }
    internal bool InputHeld => PolledKeys.Any(key => Raylib.IsKeyDown(key)) || Enum.GetValues<MouseButton>().Any(button => Raylib.IsMouseButtonDown(button));
    public bool Fullscreen => Raylib.IsWindowState(ConfigFlags.BorderlessWindowMode);
    public Vector2 Dpi => Raylib.GetWindowScaleDPI();
    internal WindowCaption Caption { get; }
    public string Title => Caption.GameTitle;
    public string CursorSource => OperatingSystem.IsWindows() ? cursor?.Source ?? "" : "";
    public int LoadedCursors => OperatingSystem.IsWindows() ? cursor?.LoadedCount ?? 0 : 0;
    public unsafe nint Handle => (nint)Raylib.GetWindowHandle();

    public PlayerWindow(int logicalWidth, int logicalHeight, int width, int height, bool hidden = false, string? title = null)
        : this(logicalWidth, logicalHeight, width, height, hidden, title, null) { }

    internal PlayerWindow(int logicalWidth, int logicalHeight, int width, int height, bool hidden, string? title, Win32ConsoleShortcut? consoleShortcut, Func<string?>? translatedTitle = null)
    {
        _ = Viewport.Fit(logicalWidth, logicalHeight, width, height);
        LogicalWidth = logicalWidth; LogicalHeight = logicalHeight;
        Caption = new(title, Raylib.SetWindowTitle, translatedTitle);
        Raylib.SetConfigFlags(ConfigFlags.ResizableWindow | ConfigFlags.HighDpiWindow | ConfigFlags.AlwaysRunWindow | (hidden ? ConfigFlags.HiddenWindow : 0));
        Raylib.InitWindow(width, height, Title);
        if (!Raylib.IsWindowReady()) throw new InvalidOperationException("Window initialization failed.");
        try
        {
            if (OperatingSystem.IsWindows())
            {
                RefreshTheme();
                textInput = new(Handle) { ConsoleShortcut = consoleShortcut, RequestRepaint = () => repaintRequested = true };
                cursor = new(Handle);
            }
        }
        catch { if (OperatingSystem.IsWindows()) textInput?.Dispose(); Raylib.CloseWindow(); throw; }
        Raylib.SetExitKey(KeyboardKey.Null);
    }

    public void SetFullscreen(bool enabled)
    {
        if (Fullscreen == enabled) return;
        repaintRequested = true;
        Raylib.ToggleBorderlessWindowed();
    }
    internal void StepScale(int direction)
    {
        int index = 0;
        while (index < WindowSizing.Scales.Count - 1 && WindowSizing.Scales[index] != scale) index++;
        SetScale(WindowSizing.Scales[Math.Clamp(index + direction, 0, WindowSizing.Scales.Count - 1)]);
    }
    public bool GetImeOpened(string name) => OperatingSystem.IsWindows() && textInput?.GetOpened(name) == true;
    public bool SetImeOpened(string name, bool opened) => OperatingSystem.IsWindows() && textInput?.SetOpened(name, opened) == true;
    public void SetScale(double value)
    {
        ApplyScale(value); ScaleSelected?.Invoke(value);
    }
    private void ApplyScale(double value)
    {
        if (!WindowSizing.Scales.Contains(value)) throw new ArgumentOutOfRangeException(nameof(value));
        repaintRequested = true;
        scale = value; SetFullscreen(false);
        // Cocoa takes window sizes in points. The Retina backing scale is already in GetRenderWidth/Height.
        var size = WindowSizing.Size(LogicalWidth, LogicalHeight, scale, OperatingSystem.IsMacOS() ? 1 : Dpi.X);
        Raylib.SetWindowSize(size.Width, size.Height);
    }
    internal void RestoreSize(GameOptions options, PerformanceSetting<double> preference, bool initial)
    {
        bool full = !initial && Fullscreen;
        if (options.Width == 0 && options.Height == 0)
            ApplyScale(preference.Source == UiText.PsSaved ? WindowSizing.FitSaved(LogicalWidth, LogicalHeight, preference.Value, Handle, Dpi.X) : preference.Value);
        else if (!initial)
        {
            repaintRequested = true;
            SetFullscreen(false); scale = preference.Value;
            var size = WindowSizing.Size(LogicalWidth, LogicalHeight, scale);
            Raylib.SetWindowSize(options.Width > 0 ? options.Width : size.Width, options.Height > 0 ? options.Height : size.Height);
        }
        if (full) SetFullscreen(true);
    }
    internal (PlayerInput Input, bool Handled) FilterMuteShortcut(PlayerInput input, bool allowMute = true) =>
        ApplyMuteShortcut(input, allowMute, ToggleMute, ref swallowMute);

    internal (PlayerInput Input, bool Handled) FilterRestartShortcut(PlayerInput input, bool allowRestart) =>
        ApplyRestartShortcut(input, allowRestart, RestartGame, ref swallowRestart);

    internal static (PlayerInput Input, bool Handled) ApplyMuteShortcut(PlayerInput input, bool allowMute, Action? toggleMute, ref bool swallowKey) =>
        FilterControlKey(input, (int)KeyboardKey.M, allowMute, toggleMute, ref swallowKey);

    internal static (PlayerInput Input, bool Handled) ApplyRestartShortcut(PlayerInput input, bool allowRestart, Action? restart, ref bool swallowKey) =>
        FilterControlKey(input, (int)KeyboardKey.R, allowRestart && input.DownKeys.Any(k => k is 340 or 344), restart, ref swallowKey);

    private static (PlayerInput Input, bool Handled) FilterControlKey(PlayerInput input, int key, bool allowed, Action? invoke, ref bool swallowKey)
    {
        bool triggered = !swallowKey;
        if (triggered)
        {
            if (!allowed || invoke is null || !input.PressedKeys.Contains(key) ||
                input.DownKeys.Any(k => k is 342 or 346) || !input.DownKeys.Any(k => k is 341 or 345)) return (input, false);
            invoke();
        }
        // The modifiers may be released first; keep swallowing across dialogs and world changes.
        swallowKey = !input.ReleasedKeys.Contains(key) && (input.DownKeys.Contains(key) || input.PressedKeys.Contains(key));
        return (input with { PressedKeys = Without(input.PressedKeys), DownKeys = Without(input.DownKeys),
            ReleasedKeys = Without(input.ReleasedKeys), Text = triggered ? "" : input.Text }, triggered);

        IReadOnlyList<int> Without(IReadOnlyList<int> keys) => !keys.Contains(key) ? keys :
            keys.Count == 1 ? [] : keys.Where(k => k != key).ToArray();
    }

    public PlayerInput ApplyShortcuts(PlayerInput input, bool allowMute = true)
    {
        bool alt = input.DownKeys.Any(k => k is 342 or 346), control = input.DownKeys.Any(k => k is 341 or 345);
        var mute = FilterMuteShortcut(input, allowMute);
        if (mute.Handled) return mute.Input;
        input = mute.Input;
        int key = input.PressedKeys.FirstOrDefault(k => k == 300 || alt && k == 257 || control && k is 61 or 45);
        if (key == 0) return input;
        if (key is 300 or 257) SetFullscreen(!Fullscreen);
        else StepScale(key == 61 ? 1 : -1);
        return input with { PressedKeys = input.PressedKeys.Where(k => k != key).ToArray(), DownKeys = input.DownKeys.Where(k => k != key).ToArray(), Text = "" };
    }
    internal void ResetSessionCursors()
    {
        if (OperatingSystem.IsWindows()) cursor?.Reset();
        failedCursors.Clear();
    }
    public void SetCursorSource(string source, Func<string, byte[]> read, Action<string> diagnostic)
    {
        if (!OperatingSystem.IsWindows() || cursor is null) return;
        if (failedCursors.Contains(source)) { cursor.Select("", read); return; }
        try { cursor.Select(source, read); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or System.ComponentModel.Win32Exception or OverflowException)
        { failedCursors.Add(source); cursor.Select("", read); diagnostic($"cursor:{source}: {ex.Message}"); }
    }

    public PlayerInput ReadInput()
    {
        Vector2 screen = Raylib.GetMousePosition();
        if (screen != previousMouse) { previousMouse = screen; repaintRequested = true; }
        Vector2 output = screen * new Vector2((float)FramebufferWidth / Raylib.GetScreenWidth(), (float)FramebufferHeight / Raylib.GetScreenHeight());
        Span<int> pressed = stackalloc int[PolledKeys.Length + 1]; // Win32's intercepted F12 is appended last.
        Span<int> released = stackalloc int[PolledKeys.Length];
        Span<int> down = stackalloc int[PolledKeys.Length];
        int pressedCount = 0, releasedCount = 0, downCount = 0;
        foreach (var key in PolledKeys)
        {
            if (Raylib.IsKeyPressed(key)) pressed[pressedCount++] = (int)key;
            if (Raylib.IsKeyReleased(key)) released[releasedCount++] = (int)key;
            if (Raylib.IsKeyDown(key)) down[downCount++] = (int)key;
        }
        string committed = "", composition = ""; int cursor = 0;
        if (OperatingSystem.IsWindows() && textInput is not null)
        { if (textInput.TakeScreenshotPress()) pressed[pressedCount++] = (int)KeyboardKey.F12; committed = textInput.DrainCommittedText(); composition = textInput.Composition; cursor = textInput.CompositionCursor; }
        else
        {
            StringBuilder? builder = null; int codepoint;
            while ((codepoint = Raylib.GetCharPressed()) != 0) if (Rune.IsValid(codepoint)) (builder ??= new()).Append(new Rune(codepoint).ToString());
            committed = builder?.ToString() ?? "";
        }
        return new(Viewport.ToLogical(output), Viewport.Contains(output), Raylib.IsMouseButtonPressed(MouseButton.Left), Raylib.IsMouseButtonReleased(MouseButton.Left), Raylib.IsMouseButtonPressed(MouseButton.Right), Raylib.GetMouseWheelMove(),
            pressed[..pressedCount].ToArray(), released[..releasedCount].ToArray(), down[..downCount].ToArray(), committed, composition, cursor,
            Raylib.IsMouseButtonDown(MouseButton.Right), Raylib.IsMouseButtonReleased(MouseButton.Right));
    }

    public void SetTextCaret(Vector2 logical, float height)
    {
        if (OperatingSystem.IsWindows()) textInput?.SetCaret(logical, height, Viewport, FramebufferWidth, FramebufferHeight);
    }
    public void SetTextInput(SceneObject? focused)
    {
        if (OperatingSystem.IsWindows()) textInput?.SetInputMode(focused?.Kind is SceneObjectKind.Edit or SceneObjectKind.Memo ? focused.Name : null,
            focused?.Get(PropertyType.PR_IMEMODE).AsInt() ?? 3, focused?.Get(PropertyType.PR_READONLY).AsBool() ?? true);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (OperatingSystem.IsWindows()) cursor?.Dispose();
        if (OperatingSystem.IsWindows()) textInput?.Dispose();
        Raylib.CloseWindow();
    }
}
