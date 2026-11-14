using LiveMaker.Core.Archive;
using LiveMaker.Core.Db;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Expressions;

/// <summary>Reusable expression environment; VM-specific functions and system variables are injected.</summary>
public sealed class ExpressionRuntime : IExpressionContext
{
    public ExpressionRuntime(LmEncoding? encoding = null)
    {
        Encoding = encoding ?? new(); Bytes = new(Encoding.GameEncoding); Characters = new(Encoding.GameEncoding);
        Evaluator = new(this); Functions = new(this);
    }
    public VariableStore Variables { get; } = new();
    public MemoryDatabase Database { get; } = new();
    public LmEncoding Encoding { get; }
    public LegacyByteView Bytes { get; }
    internal LegacyChrCodec Characters { get; }
    public string Concat(string left, string right) => Characters.Concat(left, right);
    public GameFileSystem? Files { get; set; }
    public ExpressionEvaluator Evaluator { get; }
    public FunctionLibrary Functions { get; }
    public Func<string, ValueReference?>? SystemResolver { get; set; }
    public Func<CalcFunction, IReadOnlyList<FunctionArgument>, LmValue?>? HostFunction { get; set; }
    public Action<string, string>? ReportUnimplemented { get; set; }
    public string TempVariable { get; set; } = "";
    public ValueReference? Resolve(string name)
    {
        if (name.Equals("@Temp", StringComparison.OrdinalIgnoreCase)) return Variables.Resolve(TempVariable);
        if (name.StartsWith('@')) return SystemResolver?.Invoke(name);
        if (ExpressionConstants.TryGet(name, out var value)) return new(() => value);
        return Variables.Resolve(name);
    }
    public LmValue Invoke(CalcFunction function, IReadOnlyList<FunctionArgument> arguments) => Functions.Invoke(function, arguments);
    internal LmValue Unimplemented(CalcFunction function)
    {
        ReportUnimplemented?.Invoke("func", function.ToString());
        return FunctionLibrary.DefaultResult(function);
    }
}

public static class ExpressionConstants
{
    private static readonly string[] NativeKinds = ["LT_NONE", "LT_AUDIO", "LT_BOX", "LT_BUTTON", "LT_CINEMA", "LT_EDIT", "LT_FIRE", "LT_HTTP", "LT_IMAGES", "LT_LABEL", "LT_MAP", "LT_MEMO", "LT_MENU", "LT_MES", "LT_PARTICLE", "LT_TIMER", "LT_VIDEO", "LT_SOUND", "LT_MAPIMG", "LT_WAVE", "LT_TILE", "LT_SLIDER", "LT_SCROLLBAR", "LT_GAUGE", "LT_CGLABEL", "LT_PREVMENU", "LT_PROPMOTION", "LT_CABINET"];
    private static readonly Dictionary<string, LmValue> Values = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRUE"] = true, ["FALSE"] = false, ["PT_INT"] = 1, ["PT_FLOAT"] = 2, ["PT_BOOL"] = 3, ["PT_STR"] = 4,
        ["BACKSURFACE"] = SceneGraph.BackSurface, ["FRONTSURFACE"] = SceneGraph.FrontSurface, ["ALL"] = "ALL",
        ["PM_NONE"] = 0, ["PM_SNOW"] = 1, ["PM_STAR"] = 2, ["PM_FLUFF"] = 3, ["PM_TWISTER"] = 4,
        ["PR_PARAM1"] = (int)PropertyType.PR_PARAM - 1,
        ["VkmBACK"] = 8, ["VkmTAB"] = 9, ["VkmRETURN"] = 13, ["VkmSHIFT"] = 16, ["VkmCONTROL"] = 17,
        ["VkmALT"] = 18, ["VkmPAUSE"] = 19, ["VkmCAPITAL"] = 20, ["VkmESCAPE"] = 27, ["VkmSPACE"] = 32,
        ["VkmPAGEUP"] = 33, ["VkmPAGEDOWN"] = 34, ["VkmEND"] = 35, ["VkmHOME"] = 36,
        ["VkmLEFT"] = 37, ["VkmUP"] = 38, ["VkmRIGHT"] = 39, ["VkmDOWN"] = 40, ["VkmINSERT"] = 45, ["VkmDELETE"] = 46
    };
    static ExpressionConstants()
    {
        for (int i = 0; i < NativeKinds.Length; i++) Values[NativeKinds[i]] = i;
    }
    public static bool TryGet(string name, out LmValue value)
    {
        if (Values.TryGetValue(name, out value)) return true;
        if (name.StartsWith("COP_", StringComparison.OrdinalIgnoreCase) && Enum.TryParse<Cinema.CinemaProperty>(name, true, out var cinemaProperty))
        { value = (int)cinemaProperty; return true; }
        if (name.StartsWith("PR_", StringComparison.OrdinalIgnoreCase) && Enum.TryParse<PropertyType>(name, true, out var property)) { value = (int)property - 1; return true; }
        if (name.StartsWith("Vkm", StringComparison.OrdinalIgnoreCase))
        {
            var key = name[3..].ToUpperInvariant();
            if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) { value = (int)key[0]; return true; }
            if (key.StartsWith('F') && LmValue.ParseInt(key[1..], 0) is >= 1 and <= 12) { value = 111 + LmValue.ParseInt(key[1..], 0); return true; }
        }
        value = LmValue.Zero; return false;
    }
}
