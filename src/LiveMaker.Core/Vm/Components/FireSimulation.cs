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
    private int tablePower = -1;
    private readonly byte[] diffusion = new byte[1024];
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
            for (int i = 0; i < cooling.Length; i++) cooling[i] = (byte)EffectRandom.Integer(ref random, 9);
            Image = new(w, h, new byte[w * h * 4]); tick = ElapsedMs / 40;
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
        if (tablePower != power)
        {
            tablePower = power;
            double divisor = (128.0 - power) / 128 * 1.2825 + 4.2175;
            for (int i = 0; i < diffusion.Length; i++)
                diffusion[i] = (byte)Math.Clamp((int)Math.Round(i / (divisor - 0.05 * Math.Pow((1023 - i) / 1023.0, 3))), 0, 254);
        }
        for (int y = 0; y < height - 2; y++)
            for (int x = 1; x < width - 1; x++)
            {
                int i = y * width + x;
                int sum = heat[i] + heat[i + width - 1] + heat[i + width + 1] + heat[i + 2 * width];
                int value = diffusion[sum] - cooling[((y + 1 + driftY) % height) * width + (x + driftX) % width];
                heat[i] = (byte)Math.Clamp(value, 16, 254);
            }
    }
    private void Render()
    {
        if (Image is null) return;
        for (int i = 0; i < heat.Length; i++)
        {
            int v = heat[i], p = i * 4;
            int a = Palette[Math.Min(7, v / 32)], b = Palette[Math.Min(8, v / 32 + 1)];
            double t = v % 32 / 32.0;
            for (int c = 0; c < 3; c++)
            { int shift = (2 - c) * 8; Image.Pixels[p + c] = (byte)Math.Round(((a >> shift) & 255) * (1 - t) + ((b >> shift) & 255) * t); }
            Image.Pixels[p + 3] = v <= 16 ? (byte)0 : (byte)255;
        }
        Revision++;
    }
    private static readonly int[] Palette = [0, 0x662703, 0x923e04, 0xbe5506, 0xdf7509, 0xf39d0d, 0xffc037, 0xffd373, 0xffe6af];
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
