namespace LiveMaker.Player.Input;

/// <summary>Window-thread only. Remember each initial F3 down even if its up arrives before the next frame.</summary>
internal sealed class Win32ConsoleShortcut
{
    private int pending;

    public static Win32ConsoleShortcut? ForGame(GameOptions options) =>
        OperatingSystem.IsWindows() && options.AllowsDeveloperWindows ? new() : null;

    public bool Consume(uint message, nuint key, nint flags)
    {
        const uint down = 0x100, up = 0x101, sysDown = 0x104, sysUp = 0x105;
        if (key != 0x72 || message is not (down or up or sysDown or sysUp)) return false; // VK_F3
        if (message is down or sysDown && (flags & (1 << 30)) == 0) pending++; // Previous key state: ignore auto-repeat.
        return true;
    }

    public bool TakePress()
    {
        if (pending == 0) return false;
        pending--; return true;
    }
}
