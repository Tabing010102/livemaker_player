using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using static LiveMaker.Core.Vm.NativeSaveMapper;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private void CaptureVariableStack(SaveRecord record)
    {
        if (!record.Fields.Any(f => f.Name == "VariableStack")) return;
        var mapper = Mapper;
        record["VariableStack"].Value = Expressions.Variables.ValueStack.Select(group => mapper.Record("PushedVariables",
            L("Variables", group.Select(v => mapper.Record("PushedVariable", I("Type", (int)v.Value.Type),
                mapper.S("Name", v.Name), R("Value", mapper.Parameter(v.Value))))))).ToList();
    }

    private SavedPushedVariable[][]? CaptureLegacyVariableStack(SaveRecord record) => record.Fields.Any(f => f.Name == "VariableStack") ? null
        : Expressions.Variables.ValueStack.Select(group => group.Select(v => new SavedPushedVariable(v.Name, v.Value.Type, v.Value.IsArray,
            v.Value.Dimensions.ToArray(), v.Value.Values.Select(SavedValue.From).ToArray())).ToArray()).ToArray();

    private void RestoreVariableStack(SaveRecord record, SavedPushedVariable[][]? legacy)
    {
        if (legacy is not null)
        {
            Expressions.Variables.RestoreValueStack(legacy.Select(group => (IReadOnlyList<PushedVariable>)group.Select(v =>
            {
                var variable = new LmVariable(v.Type);
                if (v.IsArray) variable.Resize(v.Dimensions);
                if (variable.Count != v.Values.Length) throw new InvalidDataException("Pushed variable dimensions do not match its elements.");
                for (var i = 0; i < v.Values.Length; i++) variable.Set(v.Values[i].Value(), i);
                return new PushedVariable(v.Name, variable);
            }).ToArray()));
            return;
        }
        var groups = record.Fields.FirstOrDefault(f => f.Name == "VariableStack")?.Value as List<SaveRecord> ?? [];
        Expressions.Variables.RestoreValueStack(groups.Select(group => (IReadOnlyList<PushedVariable>)group.Records("Variables").Select(v =>
        {
            var variable = new LmVariable((OperandType)v.Get<int>("Type"));
            var value = v.Record("Value"); var dimensions = value.Records("Dimensions").Select(d => d.Get<int>("Value")).ToArray();
            var elements = value.Records("Elements");
            if (dimensions.Length > 0) variable.Resize(dimensions);
            else if (elements.Count != 1) variable.Resize(elements.Count);
            if (variable.Count != elements.Count) throw new InvalidDataException("Pushed variable dimensions do not match its elements.");
            for (var i = 0; i < elements.Count; i++) variable.Set(Value(elements[i]["Value"]), i);
            return new PushedVariable(v.Text("Name"), variable);
        }).ToArray()));
    }
}
