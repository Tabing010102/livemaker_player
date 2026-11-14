using System.Numerics;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

public sealed partial class PresentationRenderer
{
    private readonly List<RenderTexture2D> waveTargets = [];
    private readonly Dictionary<WaveItem, int> preparedWaves = new(ReferenceEqualityComparer.Instance);
    private void PrepareWave(WaveItem wave)
    {
        int index = preparedWaves.Count;
        if (waveTargets.Count <= index) waveTargets.Add(Raylib.LoadRenderTexture(OutputWidth, OutputHeight));
        if (waveTargets[index].Texture.Width != OutputWidth || waveTargets[index].Texture.Height != OutputHeight)
        { Raylib.UnloadRenderTexture(waveTargets[index]); waveTargets[index] = Raylib.LoadRenderTexture(OutputWidth, OutputHeight); }
        Raylib.BeginTextureMode(waveTargets[index]); Raylib.ClearBackground(Color.Blank);
        foreach (var item in wave.Children.Items) DrawItem(item);
        Raylib.EndTextureMode(); preparedWaves[wave] = index;
    }
    private void DrawWave(WaveItem wave)
    {
        var texture = waveTargets[preparedWaves[wave]].Texture;
        Raylib.EndBlendMode();
        Rlgl.SetBlendFactorsSeparate(1, 0x0303, 1, 0x0303, 0x8006, 0x8006);
        Raylib.BeginBlendMode(BlendMode.CustomSeparate);
        var bounds = OutputRect(wave.Bounds);
        int top = Math.Clamp((int)MathF.Floor(bounds.Y), 0, OutputHeight), bottom = Math.Clamp((int)MathF.Ceiling(bounds.Y + bounds.Height), 0, OutputHeight);
        for (int y = top; y < bottom; y++)
        {
            float logicalY = (y - bounds.Y) / Viewport.Scale;
            float dx = MathF.Sin(logicalY * MathF.Tau / Math.Max(1, wave.Wavelength) - wave.Phase) * wave.Amplitude * Viewport.Scale;
            Raylib.DrawTexturePro(texture, new(bounds.X, OutputHeight - y - 1, bounds.Width, -1), new(bounds.X + dx, y, bounds.Width, 1), Vector2.Zero, 0, Color.White);
        }
    }
    private void TrimWaves()
    {
        while (waveTargets.Count > preparedWaves.Count) { Raylib.UnloadRenderTexture(waveTargets[^1]); waveTargets.RemoveAt(waveTargets.Count - 1); }
    }
    private void ReleaseWaves() { foreach (var target in waveTargets) Raylib.UnloadRenderTexture(target); waveTargets.Clear(); preparedWaves.Clear(); }
}
