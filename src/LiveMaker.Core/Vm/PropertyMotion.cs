using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

/// <summary>A millisecond property animation, independent of the Cinema frame clock.</summary>
public sealed class PropertyMotion(string targetName, PropertyType property, double value, int durationMs, int moveType)
{
    public string TargetName { get; internal set; } = targetName;
    public PropertyType Property { get; } = property;
    public double Value { get; } = value;
    public int DurationMs { get; } = durationMs;
    public int MoveType { get; } = moveType;
    public double InitialValue { get; internal set; }
    public long ElapsedMs { get; internal set; }
    public bool Initialized { get; internal set; }
    public bool Anonymous { get; internal set; }
    internal SceneObject? Target { get; set; }

    public double Evaluate() => ElapsedMs == 0 ? InitialValue : ElapsedMs >= (long)DurationMs - 1 ? Value : MoveType switch
    {
        1 => Value - Math.Sin((DurationMs - ElapsedMs - 1) * Math.PI / (2.0 * DurationMs)) * (Value - InitialValue),
        2 => InitialValue + Math.Sin(ElapsedMs * Math.PI / (2.0 * DurationMs)) * (Value - InitialValue),
        _ => InitialValue + ElapsedMs * (Value - InitialValue) / DurationMs
    };
}
