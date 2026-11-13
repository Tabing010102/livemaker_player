using System.Numerics;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

public sealed partial class PresentationRenderer
{
    private readonly List<(RenderTexture2D From, RenderTexture2D To, RenderTexture2D Result)> cinemaTargets = [];
    private readonly Dictionary<CinemaTransitionItem, int> preparedCinema = new(ReferenceEqualityComparer.Instance);

    private void PrepareCinemaTransitions(PresentationList list)
    {
        preparedCinema.Clear();
        foreach (var item in list.Items.OfType<CinemaTransitionItem>())
        {
            int index = preparedCinema.Count;
            if (cinemaTargets.Count <= index) cinemaTargets.Add((Raylib.LoadRenderTexture(OutputWidth, OutputHeight), Raylib.LoadRenderTexture(OutputWidth, OutputHeight), Raylib.LoadRenderTexture(OutputWidth, OutputHeight)));
            var pair = cinemaTargets[index];
            if (pair.From.Texture.Width != OutputWidth || pair.From.Texture.Height != OutputHeight)
            {
                Raylib.UnloadRenderTexture(pair.From); Raylib.UnloadRenderTexture(pair.To); Raylib.UnloadRenderTexture(pair.Result);
                cinemaTargets[index] = pair = (Raylib.LoadRenderTexture(OutputWidth, OutputHeight), Raylib.LoadRenderTexture(OutputWidth, OutputHeight), Raylib.LoadRenderTexture(OutputWidth, OutputHeight));
            }
            Layer(pair.From, item.From); Layer(pair.To, item.To); preparedCinema[item] = index;
            Raylib.BeginTextureMode(pair.Result); Raylib.ClearBackground(Color.Blank);
            ComposeCinemaTransition(item, pair.From, pair.To);
            Raylib.EndTextureMode();
        }

        void Layer(RenderTexture2D target, PresentationList value)
        {
            Raylib.BeginTextureMode(target); Raylib.ClearBackground(Color.Blank);
            foreach (var child in value.Items) DrawItem(child);
            Raylib.EndTextureMode();
        }
    }

    private void DrawCinemaTransition(CinemaTransitionItem item)
    {
        var pair = cinemaTargets[preparedCinema[item]];
        Raylib.EndBlendMode(); Raylib.EndShaderMode();
        DrawPremultipliedLayer(pair.Result, 1, false);
        Raylib.BeginShaderMode(shader); Blend(false);
    }

    private void ComposeCinemaTransition(CinemaTransitionItem item, RenderTexture2D fromLayer, RenderTexture2D toLayer)
    {
        float p = Math.Clamp(item.Progress, 0, 1);
        // Intermediate layers contain premultiplied color. Weight both color and alpha once.
        switch (item.NativeType)
        {
            case 1: DrawPremultipliedLayer(fromLayer, 1 - p, true); DrawPremultipliedLayer(toLayer, p, true); break;
            case 12: case 13:
                DrawPremultipliedLayer(p < .5f ? fromLayer : toLayer, 1, false);
                Fill(item.NativeType == 12 ? Color.White : Color.Black, 1 - Math.Abs(p * 2 - 1)); break;
            case 14: DrawPremultipliedLayer(toLayer, 1, false); Fill(Color.White, 1 - p); break;
            default: DrawPremultipliedLayer(toLayer, 1, false); break;
        }
        void Fill(Color color, float opacity)
        {
            Blend(false); color.A = (byte)MathF.Round(opacity * 255);
            Raylib.DrawRectangleRec(OutputRect(item.Bounds), color); Raylib.EndBlendMode();
        }
    }

    private void DrawPremultipliedLayer(RenderTexture2D target, float opacity, bool additive)
    {
        Rlgl.SetBlendFactorsSeparate(1, additive ? 1 : 0x0303, 1, additive ? 1 : 0x0303, 0x8006, 0x8006);
        Raylib.BeginBlendMode(BlendMode.CustomSeparate);
        byte tint = (byte)MathF.Round(opacity * 255);
        Raylib.DrawTextureRec(target.Texture, new(0, 0, OutputWidth, -OutputHeight), Vector2.Zero, new Color(tint, tint, tint, tint));
        Raylib.EndBlendMode();
    }

    private void ReleaseCinemaTransitions()
    {
        foreach (var pair in cinemaTargets) { Raylib.UnloadRenderTexture(pair.From); Raylib.UnloadRenderTexture(pair.To); Raylib.UnloadRenderTexture(pair.Result); }
        cinemaTargets.Clear(); preparedCinema.Clear();
    }
}
