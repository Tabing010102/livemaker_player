using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private void CreatePropertyMotion(LsbCommand command)
    {
        var name = Evaluate(command, "Name", LmValue.Empty).AsString();
        var motion = new PropertyMotion(Evaluate(command, "ObjName").AsString(),
            PropertyDefaults.FromRuntimeId(Evaluate(command, "ObjProp").AsInt()), Evaluate(command, "Value").AsFloat(),
            Evaluate(command, "Time").AsInt(), Evaluate(command, "MoveType").AsInt()) { Anonymous = name.Length == 0 };
        if (motion.Anonymous)
        {
            int id = 0;
            do { name = "\x03propmotion:" + (id++).ToString(System.Globalization.CultureInfo.InvariantCulture); } while (Scene.Find(name) is not null);
        }
        var item = Scene.Create(name, SceneObjectKind.PropMotion, "\x03");
        item.Origin = Location; item.PropertyMotion = motion;
        item.Set(PropertyType.PR_PAUSED, Evaluate(command, "Paused").AsBool());
    }

    private void UpdatePropertyMotions(long deltaMs)
    {
        foreach (var item in Scene.Objects.Where(o => o.PropertyMotion is not null).OrderBy(o => o.Order).ToArray())
        {
            var motion = item.PropertyMotion!;
            if (Scene.Find(item.Name) != item) continue;
            if (motion.Initialized && (motion.Target is null || Scene.Find(motion.Target.Name) != motion.Target)) { Scene.Delete(item.Name); continue; }
            if (item.Get(PropertyType.PR_PAUSED).AsBool() || Scene.InCabinet(item)) continue;
            if (!motion.Initialized)
            {
                motion.Target = Scene.Find(motion.TargetName);
                if (motion.Target is null || motion.Target == item || !Enum.IsDefined(motion.Property) || motion.Property == PropertyType.PR_NONE) { Scene.Delete(item.Name); continue; }
                motion.InitialValue = GetProperty(motion.Target.Name, motion.Property).AsFloat(); motion.Initialized = true;
            }
            motion.TargetName = motion.Target!.Name;
            var value = motion.Evaluate();
            // TFloatParam.GetInteger truncates toward zero (175438 -> 12AFC, x87 RC=11).
            LmValue converted = motion.Property is PropertyType.PR_FLOATZOOMX or PropertyType.PR_FLOATZOOMY or PropertyType.PR_FLOATANGLE
                or PropertyType.PR_PARAM or PropertyType.PR_PARAM2 or PropertyType.PR_PARAM3
                ? LmValue.From(value) : LmValue.From((int)Math.Clamp(Math.Truncate(value), int.MinValue, int.MaxValue));
            SetProperty(motion.TargetName, motion.Property, converted);
            if (motion.ElapsedMs != 0 && motion.ElapsedMs >= (long)motion.DurationMs - 1) Scene.Delete(item.Name);
            else motion.ElapsedMs = checked(motion.ElapsedMs + deltaMs);
        }
    }

    private static SavedPropertyMotion? CapturePropertyMotion(PropertyMotion? m) => m is null ? null : new(m.Target?.Name ?? m.TargetName,
        m.Property, m.Value, m.DurationMs, m.MoveType, m.InitialValue, m.ElapsedMs, m.Initialized, m.Anonymous, m.Target?.Order);

    private void CaptureNativePropertyMotion(SaveRecord record, SceneObject item, PropertyMotion motion)
    {
        Mapper.Set(record, "Target", motion.Target?.Name ?? motion.TargetName);
        Mapper.Set(record, "Property", PropertyDefaults.ToRuntimeId(motion.Property)); Mapper.Set(record, "TargetValue", motion.Value);
        Mapper.Set(record, "Duration", motion.DurationMs); Mapper.Set(record, "MotionType", motion.MoveType);
        Mapper.Set(record, "InitialValue", motion.InitialValue); Mapper.Set(record, "Native_034", (int)Math.Min(int.MaxValue, motion.ElapsedMs));
        Mapper.Set(record, "Native_042", item.Get(PropertyType.PR_PAUSED));
    }

    private static void RestorePropertyMotion(SceneObject item, SaveRecord record, SavedPropertyMotion? saved)
    {
        if (item.Kind != SceneObjectKind.PropMotion) return;
        if (saved is null) item.Set(PropertyType.PR_PAUSED, record.Get<byte>("Native_042") != 0);
        item.PropertyMotion = saved is not null ? new(saved.Target, saved.Property, saved.Value, saved.DurationMs, saved.MoveType)
        { InitialValue = saved.InitialValue, ElapsedMs = saved.ElapsedMs, Initialized = saved.Initialized, Anonymous = saved.Anonymous }
            : new(record.Text("Target"), PropertyDefaults.FromRuntimeId(record.Get<int>("Property")), NativeSaveMapper.Value(record["TargetValue"]).AsFloat(),
                record.Get<int>("Duration"), record.Get<int>("MotionType"))
            { InitialValue = NativeSaveMapper.Value(record["InitialValue"]).AsFloat(), ElapsedMs = record.Get<int>("Native_034"), Initialized = record.Get<int>("Native_034") != 0 };
    }
}
