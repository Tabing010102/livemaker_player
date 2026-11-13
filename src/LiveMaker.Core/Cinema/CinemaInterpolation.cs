namespace LiveMaker.Core.Cinema;

/// <summary>Native frame-list interpolation. Integer and floating-point denominators intentionally differ.</summary>
public static class CinemaInterpolation
{
    public static int Integer(int start, int end, long frame, long duration, bool hasSuccessor = false, byte curve = 0)
    {
        long count = Math.Max(1, duration) + (hasSuccessor ? 1 : 0);
        if (frame <= 0) return start;
        if (frame >= count - 1) return end;
        long delta = (long)end - start;
        if (curve == 0) return checked((int)(start + (long)((decimal)frame * delta / (count - 1))));
        double angle = (curve == 1 ? count - frame - 1 : frame) * (Math.PI / 2) / count;
        long change = (long)Math.Round(Math.Sin(angle) * delta, MidpointRounding.ToEven);
        return checked((int)(curve == 1 ? end - change : start + change));
    }

    public static double Real(double start, double end, long frame, long duration, bool hasSuccessor = false, byte curve = 0)
    {
        long count = Math.Max(1, duration) + (hasSuccessor ? 1 : 0);
        if (frame <= 0) return start;
        if (frame >= count - 1) return end;
        if (curve == 0) return start + (end - start) * frame / count;
        double angle = (curve == 1 ? count - frame - 1 : frame) * (Math.PI / 2) / count;
        double change = Math.Sin(angle) * (end - start);
        return curve == 1 ? end - change : start + change;
    }
}
