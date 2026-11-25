using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    /// <summary>Rebinds active frames and text without executing instructions, expressions or notifications again.</summary>
    public void RefreshLocalization(IReadOnlyDictionary<string, LsbScript>? previousScripts = null, IReadOnlyDictionary<string, string>? names = null)
    {
        foreach (var frame in frames)
        {
            var replacement = scripts.Load(frame.Path);
            if (!frame.Script.Commands.Select(c => (c.Type, c.LineNumber)).SequenceEqual(replacement.Commands.Select(c => (c.Type, c.LineNumber))))
                throw new InvalidDataException($"Live translation changed the command structure of {frame.Path}; restart to load this script override.");
            frame.Script = replacement;
        }
        foreach (var owner in Scene.Objects)
        {
            if (owner.TextPlayback is { Finished: false, DisplayOnly: false } playback)
            {
                var script = scripts.Load(playback.Origin.Script);
                if ((uint)playback.Origin.Instruction < script.Commands.Count && script.Commands[playback.Origin.Instruction].Text is { } word)
                    playback.Relocalize(this, owner, word, names);
            }
            else if (owner.Origin is { } origin && previousScripts?.TryGetValue(origin.Script, out var old) == true
                && (uint)origin.Instruction < old.Commands.Count)
            {
                var current = scripts.Load(origin.Script);
                if ((uint)origin.Instruction >= current.Commands.Count) continue;
                string? Literal(LsbCommand command) => command.Components.FirstOrDefault(c => c.Property == PropertyType.PR_TEXT) is { } property
                    ? (LiteralAssignments.Result(property.Expression) as Operand.String)?.Value.Text : null;
                var before = Literal(old.Commands[origin.Instruction]); var after = Literal(current.Commands[origin.Instruction]);
                if (before is not null && after is not null && owner.Get(PropertyType.PR_TEXT).AsString() == before && before != after)
                {
                    var flags = owner.MenuItems.Select(m => (m.Enabled, m.Visible, m.Selected, m.Checked)).ToArray();
                    int activeIndex = owner.Control.ActiveIndex;
                    SetProperty(owner.Name, PropertyType.PR_TEXT, after);
                    for (int i = 0; i < flags.Length && i < owner.MenuItems.Count; i++)
                    {
                        var item = owner.MenuItems[i]; (item.Enabled, item.Visible, item.Selected, item.Checked) = flags[i];
                    }
                    owner.Control.ActiveIndex = activeIndex >= 0 && activeIndex < owner.MenuItems.Count ? activeIndex : -1;
                }
            }
        }
    }

    public void ReflowLocalizedText()
    {
        viewHeights.Clear();
        foreach (var owner in Scene.Objects)
            if (owner.TextPlayback is { Finished: false, DisplayOnly: false } playback) playback.Relocalize(this, owner, playback.Text);
    }

    /// <summary>Hands device input to a host overlay without synthesizing map-out or key-up callbacks.</summary>
    public void SuspendInput()
    {
        Input.Reset();
        foreach (var owner in Scene.Objects) owner.Control.Hovered = false;
        SetEditComposition("", 0);
    }
}
