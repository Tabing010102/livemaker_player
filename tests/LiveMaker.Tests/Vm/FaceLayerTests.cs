using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Vm;

public sealed class FaceLayerTests
{
    [Fact]
    public void SampleExpressionLayerKeepsItsCharacterPositionAndPriority()
    {
        using var files = GameFileSystem.Open(TestResources.SampleGameDirectory);
        using var vm = LmVm.FromGame(files, new() { InstantText = true, TraceInstructions = true });
        var evidence = new List<object>(); var variables = new List<object>();
        string previous = "", previousVariables = ""; ScriptLocation? last = null;
        vm.Diagnostics.Trace += e =>
        {
            if (e.Kind != "cmd") return;
            var face = vm.Scene.Find("表情");
            string state = face is null ? "absent" : $"{face.Order}|{face.Parent}|{face.Get(PropertyType.PR_SOURCE)}|{face.Get(PropertyType.PR_LEFT)}|{face.Get(PropertyType.PR_TOP)}|{face.Get(PropertyType.PR_PRIORITY)}|{face.Get(PropertyType.PR_VISIBLE)}";
            if (state != previous)
            {
                evidence.Add(new { vm.Now, After = last, Before = e.Location, State = state, Origin = face?.Origin }); previous = state;
            }
            string color = vm.Expressions.Variables.Find("立ち絵顔色指定")?.Variable.Get().AsString() ?? "";
            string expression = vm.Expressions.Variables.Find("立ち絵表情指定")?.Variable.Get().AsString() ?? "";
            string variableState = color + "|" + expression;
            if (variableState != previousVariables)
            {
                variables.Add(new { vm.Now, After = last, Before = e.Location, Color = color, Expression = expression });
                previousVariables = variableState;
            }
            last = e.Location;
        };
        for (long now = 0; now < 90000 && vm.PageCount < 11 && vm.State != VmState.Faulted; now += 16)
        {
            if (now % 160 == 0) vm.AutoInput(); vm.Update(now);
        }
        var expression = vm.Scene.Find("表情"); var body = vm.Scene.Find("素体");
        var options = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("face-layer"), "property-trace.json"), JsonSerializer.Serialize(evidence, options));
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("face-layer"), "variable-trace.json"), JsonSerializer.Serialize(variables, options));
        Assert.Empty(vm.Diagnostics.Errors); Assert.NotNull(expression); Assert.NotNull(body);
        Assert.True(files.Exists(expression.Get(PropertyType.PR_SOURCE).AsString()));
        Assert.Equal(body.Get(PropertyType.PR_LEFT).AsInt(), expression.Get(PropertyType.PR_LEFT).AsInt());
        Assert.True(expression.Get(PropertyType.PR_PRIORITY).AsInt() > body.Get(PropertyType.PR_PRIORITY).AsInt());
    }
}
