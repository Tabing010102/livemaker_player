using LiveMaker.Core.Expressions;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    // Enumerate the implemented ResolveSystem cases, plus fallback storage already created by the game.
    // Probing arbitrary @names via ResolveSystem would itself report an unimplemented item.
    private static readonly string[] InspectableSystemNames = ["@1Hour", "@1Min", "@1Sec", "@ActiveCompo", "@CGDither", "@Cursor",
        "@Day", "@DisplayModeCount", "@DisplayModeIndex", "@FixedFonts", "@Fonts", "@FullScr", "@HistoryCount", "@HistoryMaxCount",
        "@Hour", "@IsDebug", "@KeyClick", "@KeyPush", "@KeyRepeat", "@LClick", "@LPush", "@MidiPort", "@MidiPorts", "@Min", "@Month",
        "@MouseX", "@MouseY", "@ParamCount", "@ParamStr", "@PCTickCount", "@PI", "@RClick", "@Result", "@RPush", "@ScrHeight", "@ScrWidth",
        "@Sec", "@SelIndex", "@SelStr", "@Sender", "@SoundON", "@StackCount", "@Temp", "@TextDelay", "@TickCount", "@Title", "@Week",
        "@WheelDown", "@WheelUp", "@Year"];

    /// <summary>Game-thread inspection only. Reading a name has no diagnostic or declaration side effects.</summary>
    public IEnumerable<string> SystemVariableNames => InspectableSystemNames.Union(systemValues.Keys, StringComparer.OrdinalIgnoreCase);
    public ValueReference? InspectSystemVariable(string name)
    {
        if (InspectableSystemNames.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            if (name.Equals("@Result", StringComparison.OrdinalIgnoreCase) && Current is null) return null;
            return Expressions.Resolve(name);
        }
        return systemValues.ContainsKey(name) ? new(() => systemValues[name], v => systemValues[name] = v) : null;
    }

    public string? FrameScript(int ownerDepth)
    {
        int index = ownerDepth - (frames.Count > 0 && frames[0].IsEvent ? 1 : 0);
        return (uint)index < frames.Count ? frames[index].Path : null;
    }

    /// <summary>Read arguments/results of suspended callers without changing Current or the variable store's depth.</summary>
    public IEnumerable<(int Depth, string Script, string Name, ValueReference Reference)> InspectFrames()
    {
        int depth = frames.Count > 0 && frames[0].IsEvent ? 1 : 0;
        foreach (var frame in frames)
        {
            yield return (depth, frame.Path, "@ParamStr", ParameterReference(frame));
            yield return (depth, frame.Path, "@Result", ResultReference(frame));
            yield return (depth, frame.Path, "@Sender", new(() => frame.Sender));
            depth++;
        }
    }
}
