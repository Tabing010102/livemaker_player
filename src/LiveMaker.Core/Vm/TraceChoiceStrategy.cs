using System.Text.RegularExpressions;

namespace LiveMaker.Core.Vm;

public enum TraceChoiceMode { Fixed, Rotate, Random }

/// <summary>Independent of script Random(): rejected activations do not consume a choice or random state.</summary>
public sealed class TraceChoiceStrategy(TraceChoiceMode mode = TraceChoiceMode.Fixed, int index = 0, uint seed = 1, IReadOnlyList<int>? prefix = null, string? preferPattern = null)
{
    private uint state = seed;
    private readonly Regex? preference = preferPattern is null ? null : new(preferPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    public long Accepted { get; private set; }
    public int Peek(int available)
    {
        if (available <= 0) throw new ArgumentOutOfRangeException(nameof(available));
        if (prefix is not null && Accepted < prefix.Count) return Math.Clamp(prefix[(int)Accepted], 0, available - 1);
        return mode switch
        {
            TraceChoiceMode.Fixed => Math.Clamp(index, 0, available - 1),
            TraceChoiceMode.Rotate => (int)((Math.Max(0, index) + Accepted) % available),
            TraceChoiceMode.Random => (int)(Next(state) % (uint)available),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }
    public void Accept() { Accepted++; state = Next(state); }
    internal int Select(IReadOnlyList<MenuItem> available)
    {
        var preferred = preference is null ? [] : Enumerable.Range(0, available.Count).Where(i => preference.IsMatch(available[i].Name)).ToArray();
        return preferred.Length == 0 ? Peek(available.Count) : preferred[Peek(preferred.Length)];
    }
    private static uint Next(uint value) => unchecked(value * 1664525 + 1013904223);
}
