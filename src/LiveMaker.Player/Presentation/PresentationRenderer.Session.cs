using LiveMaker.Core.Imaging;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

internal sealed record FrozenTransition(TransitionSettings Settings, long StartTicks, long DurationTicks,
    RgbaImage From, RgbaImage? BlurredFrom, RgbaImage? BlurredTo);

public sealed partial class PresentationRenderer
{
    // F6/F10 and notifications are composed into the normal presented image, including
    // transitions. While one is on screen keep a parallel set of game-only history surfaces.
    // The shader, atlases, scene resources and context remain shared. Ordinary frames pay no draw.
    private sealed class GameTargets
    {
        public RenderTexture2D From, To, Final, BlurFrom, BlurTo;
        public FlipEffect Effect;
        public TransitionSettings Settings = new(FlipEffect.None);
        public TimeSpan Start, Duration;
        public PresentationList Scene = new([]);
        public FinalSceneCache Cache = new();
    }
    private GameTargets? clean;

    private void Exchange(GameTargets targets)
    {
        (from, targets.From) = (targets.From, from); (to, targets.To) = (targets.To, to); (final, targets.Final) = (targets.Final, final);
        (blurredFrom, targets.BlurFrom) = (targets.BlurFrom, blurredFrom); (blurredTo, targets.BlurTo) = (targets.BlurTo, blurredTo);
        (effect, targets.Effect) = (targets.Effect, effect); (transitionSettings, targets.Settings) = (targets.Settings, transitionSettings);
        (start, targets.Start) = (targets.Start, start); (duration, targets.Duration) = (targets.Duration, duration); (scene, targets.Scene) = (targets.Scene, scene);
        (finalScene, targets.Cache) = (targets.Cache, finalScene);
    }

    internal void SetGameLayer(PresentationList game, bool overlay, TransitionSettings? transition, TimeSpan length, TimeSpan at, PresentationList? outgoing)
    {
        if (clean is null && !overlay) return;
        if (clean is null)
        {
            clean = new() { From = Copy(from), To = Raylib.LoadRenderTexture(OutputWidth, OutputHeight), Final = Copy(final),
                BlurFrom = Copy(blurredFrom), BlurTo = Copy(blurredTo), Effect = effect, Settings = transitionSettings, Start = start, Duration = duration };
        }
        Exchange(clean);
        try { if (transition is not null) TransitionTo(game, transition, length, at, outgoing); else SetScene(game); }
        finally { Exchange(clean); }
        RenderTexture2D Copy(RenderTexture2D source)
        {
            if (source.Id == 0) return default;
            var target = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
            Raylib.BeginTextureMode(target); Raylib.ClearBackground(Color.Black); DrawTarget(source, 1); Raylib.EndTextureMode(); return target;
        }
    }

    internal void RenderGameLayer(TimeSpan now, bool overlay)
    {
        if (clean is null) return;
        if (!overlay && effect == FlipEffect.None) { ReleaseGameLayer(); return; }
        Exchange(clean); try { Render(now, drawToWindow: false); } finally { Exchange(clean); }
    }
    private void ReleaseGameLayer()
    {
        if (clean is null) return;
        Exchange(clean); ReleaseTargets(); Exchange(clean); clean = null;
    }
    internal RgbaImage CaptureGameLayer() => CaptureTarget(clean?.Final ?? final);
    internal void RestoreDisplayedFrame(RgbaImage image)
    {
        finalScene.Invalidate();
        Upload(final, image);
    }
    internal FrozenTransition? CaptureTransition()
    {
        if (clean is null) return CaptureHistory();
        Exchange(clean); try { return CaptureHistory(); } finally { Exchange(clean); }
    }
    private FrozenTransition? CaptureHistory() => effect == FlipEffect.None ? null :
        new(transitionSettings, start.Ticks, duration.Ticks, CaptureTarget(from),
            blurredFrom.Id == 0 ? null : CaptureTarget(blurredFrom), blurredTo.Id == 0 ? null : CaptureTarget(blurredTo));

    internal void RestoreTransition(FrozenTransition state)
    {
        finalScene.Invalidate();
        ReleaseScreenBlur();
        effect = state.Settings.Effect; transitionSettings = state.Settings;
        start = TimeSpan.FromTicks(state.StartTicks); duration = TimeSpan.FromTicks(state.DurationTicks);
        Upload(from, state.From);
        if (effect is FlipEffect.BlurWhite or FlipEffect.BlurBlack)
        {
            if (state.BlurredFrom is not { } a || state.BlurredTo is not { } b) throw new InvalidDataException("Missing frozen blur surface.");
            blurredFrom = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
            blurredTo = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
            if (!Raylib.IsRenderTextureValid(blurredFrom) || !Raylib.IsRenderTextureValid(blurredTo)) throw new InvalidOperationException("Could not allocate screen blur targets.");
            Upload(blurredFrom, a); Upload(blurredTo, b);
        }
    }

    private static unsafe void Upload(RenderTexture2D target, RgbaImage image)
    {
        if (image.Width != target.Texture.Width || image.Height != target.Texture.Height) throw new InvalidDataException("Snapshot framebuffer size changed.");
        int stride = checked(image.Width * 4);
        var textureRows = new byte[image.Pixels.Length];
        for (int row = 0; row < image.Height; row++)
            image.Pixels.AsSpan(row * stride, stride).CopyTo(textureRows.AsSpan((image.Height - row - 1) * stride));
        fixed (byte* pixels = textureRows) Raylib.UpdateTexture(target.Texture, pixels);
    }
}
