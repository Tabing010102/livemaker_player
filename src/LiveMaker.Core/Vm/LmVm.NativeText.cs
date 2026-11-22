using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using static LiveMaker.Core.Vm.NativeSaveMapper;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private static readonly (string Field, PropertyType Property)[] NativeMessageProperties =
    [
        ("Native_0E0", PropertyType.PR_ONPLAYING), ("Native_0E4", PropertyType.PR_ONPLAYSTART),
        ("Native_0E8", PropertyType.PR_ONPLAYEND), ("Native_0EC", PropertyType.PR_ONLINK),
        ("Native_114", PropertyType.PR_ONIDLE), ("Native_0F8", PropertyType.PR_TEXTDELAY)
    ];
    private static readonly (string Field, PropertyType Property)[] NativeWordProperties =
    [
        ("Native_004", PropertyType.PR_FONTHEIGHT), ("Source", PropertyType.PR_FONTNAME),
        ("Native_00C", PropertyType.PR_FONTCOLOR), ("Native_014", PropertyType.PR_HEIGHT),
        ("Native_018", PropertyType.PR_WIDTH), ("Native_028", PropertyType.PR_LINESPACE),
        ("Native_03C", PropertyType.PR_FONTLINKCOLOR), ("Native_040", PropertyType.PR_FONTHOVERCOLOR),
        ("Native_044", PropertyType.PR_DELAY), ("Native_060", PropertyType.PR_TEXTPAUSED),
        ("Native_048", PropertyType.PR_FONTBORDERCOLOR), ("Native_05C", PropertyType.PR_ALPHA),
        ("Native_08C", PropertyType.PR_FONTSHADOWCOLOR), ("Native_090", PropertyType.PR_FONTBORDER), ("Native_094", PropertyType.PR_FONTSHADOW),
        ("Native_09C", PropertyType.PR_FONTCHANGEABLED)
    ];
    private static void ReadNativeMessage(SceneObject owner, SaveRecord record)
    {
        owner.Set(PropertyType.PR_INDEX, record.Get<int>("PageIndex"));
        foreach (var (field, property) in NativeMessageProperties) owner.Set(property, Value(record[field]));
        var word = record.Record("TextPlayback");
        foreach (var (field, property) in NativeWordProperties)
            if (word.Fields.FirstOrDefault(f => f.Name == field) is { } value) owner.Set(property, Value(value));
        owner.Set(PropertyType.PR_ANTIALIAS, word.Get<int>("Native_088") > 0);
    }
    private Dictionary<string, TextPlayback> RestoreNativeTexts(SaveRecord record)
    {
        // Resolve against staged variable/DB state before replacing any live scene or dispatching an event.
        using var staged = new LmVm(scripts, Options, Expressions.Encoding, TextMeasurer) { Now = Now };
        staged.Expressions.Variables.Restore(Expressions.Variables.Entries.Where(e => e.Scope == VariableScope.Status), true);
        staged.RestoreVariables(record, false);
        staged.Expressions.Database.Restore(Mapper.ReadDatabase(Mapper.Database(Expressions.Database, true, null)), true, null);
        staged.Expressions.Database.Restore(Mapper.ReadDatabase(record.Record("Database")), false, record.Record("Database").Text("SelectedTable"));
        var result = new Dictionary<string, TextPlayback>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in NativeComponents(record.Record("Scene")))
        {
            if (component.Fields.FirstOrDefault(f => f.Name == "GlyphStateBytes")?.Value is not byte[] { Length: > 0 } bytes) continue;
            string path = component.Text("Native_104"); int command = component.Get<int>("Native_100");
            var identity = component.Record("MessageData").Record("Format").Records("Entries").FirstOrDefault();
            if (path.Length == 0 && identity is not null) { path = identity.Text("Name"); command = identity.Get<int>("Native_008"); }
            var script = scripts.Load(path);
            if ((uint)command >= script.Commands.Count || script.Commands[command].Text is not { } word)
                throw new InvalidDataException($"Native text source is not TextIns: {path} [pc={command}].");
            var owner = new SceneObject(component.Text("Name"), SceneObjectKind.Message, 0); ReadNativeMessage(owner, component);
            result.Add(owner.Name, TextPlayback.RestoreNative(staged, owner, word, new(path, command, script.Commands[command].LineNumber), bytes, component.Get<int>("PageIndex"), Diagnostics));
        }
        return result;
    }
    private void CaptureNativeMessage(SceneObject owner, SaveRecord record)
    {
        var mapper = Mapper;
        foreach (var (field, property) in NativeMessageProperties) mapper.Set(record, field, owner.Get(property));
        var word = record.Record("TextPlayback");
        foreach (var (field, property) in NativeWordProperties) mapper.Set(word, field, owner.Get(property));
        mapper.Set(word, "Native_088", owner.Get(PropertyType.PR_ANTIALIAS).AsBool() ? 3 : 0);
        // TLiveMes.SetTextDelay updates both the script property and the active word's rate.
        mapper.Set(word, "Native_07C", owner.Get(PropertyType.PR_TEXTDELAY));
        // TLiveMes.SetOnNotify also sets TpWord+80h. Loading restores the fields independently.
        mapper.Set(record.Record("TextPlayback"), "Native_080", owner.Get(PropertyType.PR_ONNOTIFY).AsString().Length != 0);
        var data = record.Record("MessageData"); data["Pages"].Value = new List<SaveRecord>();
        foreach (var name in new[] { "CommandIndices", "PageIndices", "Timestamps" })
            data.Fields[data.Fields.FindIndex(f => f.Name == name)] = new(name, SaveStorage.FixedBytes, Array.Empty<byte>(), 0);
        if (owner.TextPlayback is not { DisplayOnly: false, Finished: false } text)
        {
            record["GlyphStateBytes"].Value = Array.Empty<byte>();
            mapper.Set(record, "PageIndex", owner.TextPlayback is null ? owner.Get(PropertyType.PR_INDEX).AsInt() : -1);
            mapper.Set(record, "Native_104", ""); mapper.Set(record, "Native_100", 0);
            data.Record("Format")["Entries"].Value = new List<SaveRecord>(); mapper.Set(data.Record("Format"), "CurrentIndex", 0);
            return;
        }
        mapper.Set(record, "PageIndex", text.PageIndex);
        mapper.Set(record, "Native_104", text.Origin.Script); mapper.Set(record, "Native_100", text.Origin.Instruction);
        mapper.Set(record, "Native_0FC", text.RecordHistory); mapper.Set(record, "Native_120", true);
        var format = record.Record("MessageData").Record("Format");
        format["Entries"].Value = new List<SaveRecord> { mapper.Record("FormatEntry", mapper.S("Name", text.Origin.Script),
            I("Native_008", text.Origin.Instruction), I("Native_00C", 0), I("Native_010", -1), I("Native_014", 0), mapper.S("Extra", "")) };
        mapper.Set(format, "CurrentIndex", 0);
        record["GlyphStateBytes"].Value = text.CaptureNative(this, owner);
    }
}
