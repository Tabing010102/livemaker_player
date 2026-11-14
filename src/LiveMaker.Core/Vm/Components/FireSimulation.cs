using LiveMaker.Core.Imaging;

namespace LiveMaker.Core.Vm;

public sealed record SavedFire(int Width, int Height, long ElapsedMs, long Tick, uint RandomState, byte[] Heat, byte[] Cooling, int DriftX, int DriftY);

/// <summary>Indexed heat diffusion at the native 40 ms cadence. Buffers are reused until resized.</summary>
public sealed class FireSimulation(uint seed)
{
    private uint random = seed;
    private byte[] heat = [], cooling = [];
    private int width, height, driftX, driftY;
    private long tick;
    public long ElapsedMs { get; private set; }
    public long Revision { get; private set; }
    public RgbaImage? Image { get; private set; }
    public void Advance(long elapsedMs, int requestedWidth, int requestedHeight, int power)
    {
        int w = Math.Clamp(requestedWidth, 8, 1024), h = Math.Clamp(requestedHeight, 8, 1024);
        if (w != width || h != height)
        {
            width = w; height = h; heat = new byte[w * h]; cooling = new byte[w * h];
            Array.Fill(heat, (byte)16);
            for (int i = 0; i < cooling.Length; i++) cooling[i] = (byte)EffectRandom.Integer(ref random, 8);
            Image = new(w, h, new byte[w * h * 4]); tick = elapsedMs / 40;
            Render();
        }
        long target = elapsedMs / 40;
        while (tick < target) { Step(Math.Clamp(power, 0, 255)); tick++; }
        if (elapsedMs / 40 != ElapsedMs / 40) Render();
        ElapsedMs = elapsedMs;
    }
    private void Step(int power)
    {
        driftY = (driftY + 1) % height;
        if ((driftY & 7) == 0) driftX = (driftX + 1) % width;
        Array.Fill(heat, (byte)254, (height - 4) * width, width * 4);
        double divisor = 4.5 - power / 256.0;
        for (int y = 0; y < height - 2; y++)
            for (int x = 1; x < width - 1; x++)
            {
                int i = y * width + x;
                int sum = heat[i] + heat[i + width - 1] + heat[i + width + 1] + heat[i + 2 * width];
                int value = (int)Math.Round(sum / divisor) - cooling[((y + driftY) % height) * width + (x + driftX) % width];
                heat[i] = (byte)Math.Clamp(value, 16, 254);
            }
    }
    private void Render()
    {
        if (Image is null) return;
        for (int i = 0; i < heat.Length; i++)
        {
            int v = Math.Max(0, heat[i] - 16), p = i * 4;
            Image.Pixels[p] = (byte)Math.Min(255, v * 3);
            Image.Pixels[p + 1] = (byte)Math.Clamp((v - 80) * 3, 0, 255);
            Image.Pixels[p + 2] = (byte)Math.Clamp((v - 160) * 3, 0, 255);
            Image.Pixels[p + 3] = v == 0 ? (byte)0 : (byte)255;
        }
        Revision++;
    }
    public SavedFire Capture() => new(width, height, ElapsedMs, tick, random, heat.ToArray(), cooling.ToArray(), driftX, driftY);
    public void Restore(SavedFire s)
    {
        if (s.Width < 8 || s.Height < 8 || s.Width > 1024 || s.Height > 1024 || s.Heat.Length != s.Width * s.Height || s.Cooling.Length != s.Heat.Length)
            throw new InvalidDataException("Invalid fire state.");
        width = s.Width; height = s.Height; ElapsedMs = s.ElapsedMs; tick = s.Tick; random = s.RandomState;
        heat = s.Heat.ToArray(); cooling = s.Cooling.ToArray(); driftX = s.DriftX; driftY = s.DriftY;
        Image = new(width, height, new byte[width * height * 4]); Render();
    }
}
