using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private void ResetRuntime(Frame frame, LabelReference target)
    {
        // The manual specifies a fresh execution stack; the native cleanup helpers
        // retain status declarations/DB and the independent PushVar value buffers.
        var (path, script, pc) = Target(target.Page.Text, target.Label);
        Scene.Clear(); events.Clear(); mediaStops.Clear(); Flip = null;
        activeEvents.Clear(); frames.Clear();
        Expressions.Variables.Clear(); Expressions.Database.Clear(keepStatus: true);
        ClearHistory(); historyFormats.Clear();
        systemValues["@TextDelay"] = 50; Expressions.TempVariable = "";
        frames.Add(new(path, script, pc, [], "", "", null, false)); Expressions.Variables.Depth = 0;
    }
}
