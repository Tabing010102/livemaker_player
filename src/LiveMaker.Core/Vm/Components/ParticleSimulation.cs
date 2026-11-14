namespace LiveMaker.Core.Vm;

public enum ParticleMotion { None, Snow, Star, Fluff, Twister }
public sealed record ParticleParameters(int Width, int Height, ParticleMotion Motion, double Param1, double Param2, double Param3,
    int DurationMs = 0, int ImageWidth = 8, int ImageHeight = 8, long ImageDurationMs = 0);
public sealed record ParticleEmission(int DelayMs, double X, double Y);
public sealed record ParticleState(long BornMs, double OriginX, double OriginY, double Phase, double Speed, double Radius,
    ParticleMotion Motion, double Param1, double Param2, double Param3);
public readonly record struct ParticlePose(double X, double Y, double Scale, double Rotation, int Priority, long AgeMs);
public sealed record SavedParticles(long ElapsedMs, long NextEmissionMs, uint RandomState, ParticleState[] Particles);

/// <summary>Fixed 60 Hz motion with exact emission times; independent of host frame partitioning.</summary>
public sealed class ParticleSimulation(uint seed)
{
    public const int MaximumParticles = 8192;
    private readonly List<ParticleState> particles = [];
    public IReadOnlyList<ParticleState> Particles => particles;
    public long ElapsedMs { get; private set; }
    private long nextEmission;
    private uint random = seed;
    public bool Drained(ParticleParameters p) => p.DurationMs > 0 && ElapsedMs >= p.DurationMs && particles.Count == 0;
    public void Advance(long elapsedMs, ParticleParameters p, Func<ParticleEmission> emit)
    {
        if (elapsedMs < ElapsedMs) throw new ArgumentOutOfRangeException(nameof(elapsedMs));
        long end = p.DurationMs > 0 ? Math.Min(elapsedMs, p.DurationMs - 1L) : elapsedMs;
        if (p.Motion == ParticleMotion.None) nextEmission = elapsedMs;
        else while (nextEmission <= end)
        {
            var emission = emit();
            particles.RemoveAll(s => !Alive(s, p, nextEmission));
            double phase = EffectRandom.Real(ref random) * Math.Tau;
            double speed = EffectRandom.Real(ref random);
            var state = new ParticleState(nextEmission, emission.X, emission.Y, phase, speed, EffectRandom.Real(ref random),
                p.Motion, p.Param1, p.Param2, p.Param3);
            if (particles.Count < MaximumParticles) particles.Add(state);
            nextEmission += Math.Max(2, emission.DelayMs);
        }
        ElapsedMs = elapsedMs;
        particles.RemoveAll(s => !Alive(s, p, elapsedMs));
    }
    public ParticlePose Pose(ParticleState s, long? atMs = null)
    {
        long age = Math.Max(0, (atMs ?? ElapsedMs) - s.BornMs);
        double t = Math.Floor(age * 60.0 / 1000), x = s.OriginX, y = s.OriginY, scale = 1, rotation = 0;
        int priority = 0;
        switch (s.Motion)
        {
            case ParticleMotion.Snow:
                x += Math.Sin(t * (0.02 + s.Speed * 0.02)) * (s.Param2 + s.Radius * Math.Max(0, s.Param3 - s.Param2));
                y += t * (s.Param1 > 0 ? s.Param1 : 0.1); break;
            case ParticleMotion.Star:
                double radius = (s.Param1 + 0.1) * Math.Pow(Math.Max(0, s.Param2), t);
                rotation = s.Param3 * (0.5 + s.Speed * 0.5) * Math.PI / 180 * t;
                x += Math.Cos(s.Phase + rotation) * radius; y += Math.Sin(s.Phase + rotation) * radius; break;
            case ParticleMotion.Fluff:
                x += t * (s.Param2 + s.Speed * (s.Param3 - s.Param2)); y -= s.Param1 * t * t; break;
            case ParticleMotion.Twister:
                double angle = t * s.Param3 * (0.5 + s.Speed * 0.5);
                scale = Math.Abs(Math.Cos(angle / 2)) * 0.5 + 0.5;
                x += Math.Sin(angle) * s.Param2 * (0.5 + s.Radius * 0.5) * scale;
                y -= t * s.Param1; priority = (int)Math.Round((scale - 0.5) * 4000 - 1000); break;
        }
        return new(x, y, scale, rotation, priority, age);
    }
    private bool Alive(ParticleState s, ParticleParameters p, long at)
    {
        var v = Pose(s, at);
        if (p.ImageDurationMs > 0 && v.AgeMs >= p.ImageDurationMs) return false;
        if (!double.IsFinite(v.X) || !double.IsFinite(v.Y)) return false;
        return s.Motion switch
        {
            ParticleMotion.Snow => v.Y - p.ImageHeight / 2.0 < Math.Max(1, p.Height),
            ParticleMotion.Star => Math.Abs(v.X - s.OriginX) <= Math.Max(1, p.Width) * 2 && Math.Abs(v.Y - s.OriginY) <= Math.Max(1, p.Height) * 2,
            ParticleMotion.Fluff => v.X + p.ImageWidth >= 0 && v.X < Math.Max(1, p.Width) && v.Y + p.ImageHeight >= 0,
            ParticleMotion.Twister => v.Y + p.ImageHeight >= 0,
            _ => false
        };
    }
    public SavedParticles Capture() => new(ElapsedMs, nextEmission, random, particles.ToArray());
    public void Restore(SavedParticles state)
    {
        ElapsedMs = state.ElapsedMs; nextEmission = state.NextEmissionMs; random = state.RandomState;
        particles.Clear(); particles.AddRange(state.Particles.Take(MaximumParticles));
    }
}

public static class EffectRandom
{
    public static uint Next(ref uint state) => state = unchecked(state * 134775813 + 1);
    public static double Real(ref uint state) => Next(ref state) / 4294967296.0;
    public static int Integer(ref uint state, int range) => (int)(((ulong)Next(ref state) * (uint)Math.Max(0, range)) >> 32);
}
