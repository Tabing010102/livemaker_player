using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Cinema;

public sealed record SavedCinemaEffect(int Root, long StartFrame, uint Random, SavedParticles? Particles, SavedFire? Fire);
public sealed record SavedCinemaEffects(uint Seed, long Frame, SavedCinemaEffect[] Effects);
public sealed class CinemaEffects(uint seed)
{
    public sealed class Instance(long startFrame, uint random)
    {
        public long StartFrame { get; } = startFrame;
        public uint Random = random;
        public ParticleSimulation? Particles { get; set; }
        public FireSimulation? Fire { get; set; }
    }
    private readonly Dictionary<int, Instance> effects = [];
    private long frame = -1;
    public Instance? Get(int root) => effects.GetValueOrDefault(root);
    public void Evaluate(CinemaTimeline timeline, long target, Func<string, long>? motionDurationMs = null)
    {
        if (target < frame) { effects.Clear(); frame = -1; }
        for (long at = frame + 1; at <= target; at++)
        {
            var snapshot = timeline.EvaluateFrame(at, includeTrails: false);
            var active = new HashSet<int>();
            foreach (var element in snapshot.Elements)
            {
                if (element.Content is not CinemaProceduralState state) continue;
                int root = element.RootTrackIndex; active.Add(root);
                if (!effects.TryGetValue(root, out var instance)) effects[root] = instance = new(timeline.GetStartFrame(root), seed ^ unchecked((uint)root * 2654435761U));
                long elapsed = (at - instance.StartFrame) * 1000 / 60 + state.LeadTimeMs;
                if (state.Particle is { } parameters)
                {
                    if (!state.RepeatedImage && state.Source.EndsWith(".lmt", StringComparison.OrdinalIgnoreCase) && motionDurationMs is not null)
                        parameters = parameters with { ImageDurationMs = motionDurationMs(state.Source) };
                    instance.Particles ??= new(instance.Random);
                    instance.Particles.Advance(Math.Max(elapsed, instance.Particles.ElapsedMs), parameters, () => new(state.Delay + EffectRandom.Integer(ref instance.Random, state.DelayRange),
                        state.Appear.X + EffectRandom.Integer(ref instance.Random, state.AppearRange.X), state.Appear.Y + EffectRandom.Integer(ref instance.Random, state.AppearRange.Y)));
                }
                else
                {
                    instance.Fire ??= new(instance.Random);
                    instance.Fire.Advance(elapsed, state.Size.X, state.Size.Y, state.Power);
                }
            }
            foreach (int root in effects.Keys.Where(k => !active.Contains(k)).ToArray()) effects.Remove(root);
        }
        frame = target;
    }
    public SavedCinemaEffects Capture() => new(seed, frame, effects.Select(p => new SavedCinemaEffect(p.Key, p.Value.StartFrame, p.Value.Random,
        p.Value.Particles?.Capture(), p.Value.Fire?.Capture())).ToArray());
    public void Restore(SavedCinemaEffects state)
    {
        frame = state.Frame; effects.Clear();
        foreach (var e in state.Effects)
        {
            var instance = effects[e.Root] = new(e.StartFrame, e.Random);
            if (e.Particles is { } particles) { instance.Particles = new(e.Random); instance.Particles.Restore(particles); }
            if (e.Fire is { } fire) { instance.Fire = new(e.Random); instance.Fire.Restore(fire); }
        }
    }
}
