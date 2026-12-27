using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

/// <summary>Runtime clock for a multi-frame GAL used by an ordinary image object.</summary>
internal sealed class ImageAnimationState(string source, long now, LiveParser? delayExpression)
{
    public string Source { get; } = source;
    public long ElapsedMs { get; set; }
    public long LastUpdate { get; set; } = now;
    public int Frame { get; set; }
    public bool Finished { get; set; }
    public bool EndRaised { get; set; }
    public LiveParser? DelayExpression { get; set; } = delayExpression;
    public int RepeatDelayMs { get; set; }
    public bool RepeatDelayEvaluated { get; set; }
}

internal sealed record SavedImageAnimation(string Source, long ElapsedMs, int Frame, bool Finished, bool EndRaised,
    int RepeatDelayMs, bool RepeatDelayEvaluated, byte[]? DelayExpression = null);
