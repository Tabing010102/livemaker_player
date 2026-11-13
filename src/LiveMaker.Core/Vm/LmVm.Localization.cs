using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    /// <summary>Rebinds active frames and text without executing instructions, expressions or notifications again.</summary>
    public void RefreshLocalization()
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
                    playback.Relocalize(this, owner, word);
            }
        }
    }

    public void ReflowLocalizedText()
    {
        foreach (var owner in Scene.Objects)
            if (owner.TextPlayback is { Finished: false, DisplayOnly: false } playback) playback.Relocalize(this, owner, playback.Text);
    }
}
