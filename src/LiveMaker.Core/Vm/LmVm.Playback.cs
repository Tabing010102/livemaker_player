using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    /// <summary>
    /// Returns whether advancing logical time can change the current VM or scene without player input.
    /// This is deliberately conservative: a false result is reserved for a stable input wait.
    /// </summary>
    public bool HasActiveTimeProgression()
    {
        if (State == VmState.Running || PendingEventCount > 0) return true;
        if (Flip is { } flip && flip.Progress(Now) < 1) return true;

        foreach (var item in Scene.Objects)
        {
            if (Scene.InCabinet(item)) continue;
            bool paused = item.Get(PropertyType.PR_PAUSED).AsBool();
            if (item.Kind is SceneObjectKind.Timer && !paused) return true;
            if (item.TextPlayback is { Playing: true, Finished: false } text && !paused && !text.AtPageBoundary) return true;
            if (item.ImageAnimation is { Finished: false } && !paused && !item.Get(PropertyType.PR_ANIPAUSED).AsBool()) return true;
            if (item.Cinema is { } cinema && !cinema.Clock.IsComplete && !paused && !item.Get(PropertyType.PR_ANIPAUSED).AsBool()) return true;
            if (item.PropertyMotion is { } motion && !paused && motion.ElapsedMs < Math.Max(0, motion.DurationMs)) return true;
            if (item.PreviewSelection is { Complete: false } && !paused) return true;
            if (item.Visual is { } && item.Kind is SceneObjectKind.Particle or SceneObjectKind.Fire or SceneObjectKind.Wave && !paused)
                return true;
            if (item.Kind == SceneObjectKind.Gauge && GetProperty(item.Name, PropertyType.PR_PLAYING).AsBool() && !paused) return true;
            if (item.Kind == SceneObjectKind.Button && GetProperty(item.Name, PropertyType.PR_PLAYING).AsBool() && !paused) return true;
        }
        return false;
    }
}
