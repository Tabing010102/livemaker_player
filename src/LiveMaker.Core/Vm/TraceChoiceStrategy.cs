namespace LiveMaker.Core.Vm;

public enum TraceChoiceMode { Fixed, Rotate, Random }

/// <summary>Independent of script Random(): rejected activations do not consume a choice or random state.</summary>
public sealed class TraceChoiceStrategy(TraceChoiceMode mode = TraceChoiceMode.Fixed, int index = 0, uint seed = 1)
{
    private uint state = seed;
    public long Accepted { get; private set; }
    public int Peek(int available)
    {
        if (available <= 0) throw new ArgumentOutOfRangeException(nameof(available));
        return mode switch
        {
            TraceChoiceMode.Fixed => Math.Clamp(index, 0, available - 1),
            TraceChoiceMode.Rotate => (int)((Math.Max(0, index) + Accepted) % available),
            TraceChoiceMode.Random => (int)(Next(state) % (uint)available),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }
    public void Accept() { Accepted++; state = Next(state); }
    private static uint Next(uint value) => unchecked(value * 1664525 + 1013904223);
}
