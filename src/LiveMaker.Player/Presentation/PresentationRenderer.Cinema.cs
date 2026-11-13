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
        Raylib.EndBlendMode();
        Rlgl.SetBlendFactorsSeparate(1, item.Alpha > 255 ? 1 : 0x0303, 1, 0x0303, 0x8006, 0x8006);
        Raylib.BeginBlendMode(BlendMode.CustomSeparate);
        Raylib.DrawTextureRec(pair.Result.Texture, new(0, 0, OutputWidth, -OutputHeight), Vector2.Zero, Color.White);
    }

    private void ComposeCinemaTransition(CinemaTransitionItem item, RenderTexture2D fromLayer, RenderTexture2D toLayer)
    {
        ComposeTransition(fromLayer, toLayer, item.Bounds, new((FlipEffect)item.NativeType, item.Reverse, item.Parameter0, item.Parameter1, Mask: item.Mask), item.Progress, item.DurationMs);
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
