namespace LiveMaker.Media.Diagnostics;

/// <summary>Owner-thread cache time, in milliseconds. The Player samples it once per frame so all
/// caches see the same instant (including deterministic virtual time). Standalone users get a monotonic clock.</summary>
public sealed class CacheLifetime
{
    public const int DefaultIdleSeconds = 30;
    public static bool ValidIdleSeconds(int value) => value is 0 or >= 5 and <= 3600;
    public int IdleSeconds
    {
        get;
        set => field = ValidIdleSeconds(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    } = DefaultIdleSeconds;
    public long? FrameMilliseconds { get; set; }
    public long Now => FrameMilliseconds ?? Environment.TickCount64;
    public bool Expired(long now, long lastUse) => IdleSeconds != 0 && now - lastUse >= IdleSeconds * 1000L;
}
