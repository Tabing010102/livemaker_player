using System.Text.Json.Serialization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;

namespace LiveMaker.Core.Vm;

internal sealed record SavedValue(OperandType Type, double Number, string Text)
{
    internal static SavedValue From(LmValue v) => new(v.Type, v.Type == OperandType.String ? 0 : v.AsFloat(), v.Type == OperandType.String ? v.AsString() : "");
    internal LmValue Value() => Type switch { OperandType.String => Text, OperandType.Float => Number, OperandType.Boolean => Number != 0, _ => (int)Number };
}
internal sealed record SavedWait(CommandType Kind, string Target, long? Remaining, bool StopEvents);
internal sealed record SavedFrame(string ResultVariable, SavedValue Result, bool IsEvent, string? EventKey, Dictionary<uint, bool> Branches, SavedWait? Wait,
    SavedValue[]? ResultItems = null, int[]? ResultShape = null, bool IsAfterLoad = false);
internal sealed record SavedMenuItem(string Name, int Group, bool Enabled, bool Visible, bool Selected, bool Checked,
    int OriginalIndex = -1, bool Settled = false, bool Leaving = false, SavedControlAnimation? Animation = null,
    PreviewImagePhase? ImagePhase = null, bool? ChildVisible = null);
internal sealed record SavedPlayedGlyph(int Index, string? Value) { public int LayoutIndex { get; init; } public double? RevealedAgo { get; init; } }
internal sealed record SavedText(byte[] Text, ScriptLocation Origin, bool RecordHistory, int GlyphIndex, int PageIndex,
    bool Playing, bool Boundary, bool Finished, bool Reported, double Remaining, string Visible, string History, SavedPlayedGlyph[] Played)
{
    public SavedPlayedGlyph[] Prepared { get; init; } = [];
    public TextPage[] Pages { get; init; } = [];
    public bool RevealPage { get; init; }
    public bool DisplayOnly { get; init; }
    public int ScrollY { get; init; }
    public int ViewHeight { get; init; }
    public string PendingNativeEvents { get; init; } = "";
    public double FadeRemaining { get; init; }
    public bool NegativeWait { get; init; }
    public int[] LocalizedConsumedControls { get; init; } = [];
}
internal sealed record SavedObject(string Name, string Parent, long Order, ScriptLocation? Origin,
    Dictionary<PropertyType, SavedValue> Properties, SavedText? Text, SavedMenuItem[] Menu, long TimerRemaining, bool Suspended, bool MediaWasPlaying, AudioPlayback? Audio,
    SavedControl? Control = null)
{
    public SavedCinema? Cinema { get; init; }
    public SavedPreviewSelection? PreviewSelection { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? PreviewChildNames { get; init; }
    public SavedPropertyMotion? PropertyMotion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SavedVisual? Visual { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SavedImageAnimation? ImageAnimation { get; init; }
}
internal sealed record SavedPropertyMotion(string Target, PropertyType Property, double Value, int DurationMs, int MoveType,
    double InitialValue, long ElapsedMs, bool Initialized, bool Anonymous, long? TargetOrder);
internal sealed record SavedCinema(long PositionTicks, long Frame, bool Complete, bool HasLooped, int AnchorX, int AnchorY, long SoundCursor)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Cinema.SavedCinemaEffects? Effects { get; init; }
    public SavedCinemaProperty[] ClipProperties { get; init; } = [];
}
internal sealed record SavedCinemaProperty(int Track, Cinema.CinemaProperty Property, SavedValue Value);
internal sealed record SavedPushedVariable(string Name, OperandType Type, bool IsArray, int[] Dimensions, SavedValue[] Values);
internal sealed record SavedPreviewSelection(int Index, long ElapsedMs, bool Complete, SavedCinema? Cinema, SavedCinema? Overlay = null);
internal sealed record SavedEvent(string? Key, ScriptLocation? Origin);
internal sealed record SavedDbStrings(string Table, string[][] Rows);
internal sealed class VmSaveSupplement
{
    public int Version { get; set; } = 1;
    public int? BrightnessModel { get; set; }
    public int? NativeSchedulerLayout { get; set; }
    public string NativeHash { get; set; } = "";
    public string[] Strings { get; set; } = [];
    public List<SavedDbStrings> DatabaseStrings { get; set; } = [];
    public SavedPushedVariable[][]? LegacyVariableStack { get; set; }
    public List<SavedFrame> Frames { get; set; } = [];
    public List<SavedObject> Objects { get; set; } = [];
    public List<SavedEvent> Events { get; set; } = [];
    public List<VmHistoryEntry> History { get; set; } = [];
    public Dictionary<string, SavedValue> SystemValues { get; set; } = [];
    public Dictionary<string, long> MediaStops { get; set; } = [];
    public uint RandomState { get; set; }
    public string TempVariable { get; set; } = "";
    public long PageCount { get; set; }
    public VmState State { get; set; }
    public ScriptLocation? Location { get; set; }
    public FlipState? Flip { get; set; }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(VmSaveSupplement))]
internal sealed partial class VmSaveJson : JsonSerializerContext;
