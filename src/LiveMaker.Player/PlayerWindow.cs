using System.Numerics;
using System.Text;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using Raylib_cs;

namespace LiveMaker.Player;

public sealed record PlayerInput(Vector2 Mouse, bool MouseInside, bool LeftPressed, bool LeftReleased, bool RightPressed,
    float Wheel, IReadOnlyList<int> PressedKeys, IReadOnlyList<int> ReleasedKeys, IReadOnlyList<int> DownKeys, string Text, string Composition, int CompositionCursor,
    bool RightDown = false, bool RightReleased = false);

public sealed class PlayerWindow : IDisposable
{
    private readonly Win32TextInput? textInput;
    private bool disposed;
    public int LogicalWidth { get; }
    public int LogicalHeight { get; }
    public int FramebufferWidth => Math.Max(1, Raylib.GetRenderWidth());
    public int FramebufferHeight => Math.Max(1, Raylib.GetRenderHeight());
    public Viewport Viewport => Viewport.Fit(LogicalWidth, LogicalHeight, FramebufferWidth, FramebufferHeight);
    public bool ShouldClose => Raylib.WindowShouldClose();
    public unsafe nint Handle => (nint)Raylib.GetWindowHandle();

    public PlayerWindow(int logicalWidth, int logicalHeight, int width, int height, bool hidden = false, string title = "LiveMaker Player")
    {
        _ = Viewport.Fit(logicalWidth, logicalHeight, width, height);
        LogicalWidth = logicalWidth; LogicalHeight = logicalHeight;
        Raylib.SetConfigFlags(ConfigFlags.ResizableWindow | (hidden ? ConfigFlags.HiddenWindow : 0));
        Raylib.InitWindow(width, height, title);
        if (!Raylib.IsWindowReady()) throw new InvalidOperationException("Window initialization failed.");
        try { if (OperatingSystem.IsWindows()) textInput = new(Handle); }
        catch { Raylib.CloseWindow(); throw; }
        Raylib.SetExitKey(KeyboardKey.Null);
    }

    public PlayerInput ReadInput()
    {
        Vector2 screen = Raylib.GetMousePosition();
        Vector2 output = screen * new Vector2((float)FramebufferWidth / Raylib.GetScreenWidth(), (float)FramebufferHeight / Raylib.GetScreenHeight());
        var pressed = new List<int>(); var released = new List<int>(); var down = new List<int>();
        foreach (var key in Enum.GetValues<KeyboardKey>().Distinct())
        {
            if (Raylib.IsKeyPressed(key)) pressed.Add((int)key);
            if (Raylib.IsKeyReleased(key)) released.Add((int)key);
            if (Raylib.IsKeyDown(key)) down.Add((int)key);
        }
        string committed = "", composition = ""; int cursor = 0;
        if (OperatingSystem.IsWindows() && textInput is not null)
        { committed = textInput.DrainCommittedText(); composition = textInput.Composition; cursor = textInput.CompositionCursor; }
        else
        {
            var builder = new StringBuilder(); int codepoint;
            while ((codepoint = Raylib.GetCharPressed()) != 0) if (Rune.IsValid(codepoint)) builder.Append(new Rune(codepoint).ToString());
            committed = builder.ToString();
        }
        return new(Viewport.ToLogical(output), Viewport.Contains(output), Raylib.IsMouseButtonPressed(MouseButton.Left), Raylib.IsMouseButtonReleased(MouseButton.Left), Raylib.IsMouseButtonPressed(MouseButton.Right), Raylib.GetMouseWheelMove(), pressed, released, down, committed, composition, cursor,
            Raylib.IsMouseButtonDown(MouseButton.Right), Raylib.IsMouseButtonReleased(MouseButton.Right));
    }

    public void SetTextCaret(Vector2 logical, float height)
    {
        if (OperatingSystem.IsWindows()) textInput?.SetCaret(logical, height, Viewport, FramebufferWidth, FramebufferHeight);
    }
    public void SetTextInput(SceneObject? focused)
    {
        if (OperatingSystem.IsWindows()) textInput?.SetInputMode(focused?.Kind == SceneObjectKind.Edit ? focused.Name : null,
            focused?.Get(PropertyType.PR_IMEMODE).AsInt() ?? 3, focused?.Get(PropertyType.PR_READONLY).AsBool() ?? true);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (OperatingSystem.IsWindows()) textInput?.Dispose();
        Raylib.CloseWindow();
    }
}
