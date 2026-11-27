using LiveMaker.Core.Imaging;
using Raylib_cs;

namespace LiveMaker.Player.Presentation;

internal sealed record FrozenTransition(TransitionSettings Settings, long StartTicks, long DurationTicks,
    RgbaImage From, RgbaImage? BlurredFrom, RgbaImage? BlurredTo);

public sealed partial class PresentationRenderer
{
    internal FrozenTransition? CaptureTransition() => effect == FlipEffect.None ? null :
        new(transitionSettings, start.Ticks, duration.Ticks, CaptureTarget(from),
            blurredFrom.Id == 0 ? null : CaptureTarget(blurredFrom), blurredTo.Id == 0 ? null : CaptureTarget(blurredTo));

    internal void RestoreTransition(FrozenTransition state)
    {
        ReleaseScreenBlur();
        effect = state.Settings.Effect; transitionSettings = state.Settings;
        start = TimeSpan.FromTicks(state.StartTicks); duration = TimeSpan.FromTicks(state.DurationTicks);
        Upload(from, state.From);
        if (effect is FlipEffect.BlurWhite or FlipEffect.BlurBlack)
        {
            if (state.BlurredFrom is not { } a || state.BlurredTo is not { } b) throw new InvalidDataException("Missing frozen blur surface.");
            blurredFrom = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
            blurredTo = Raylib.LoadRenderTexture(OutputWidth, OutputHeight);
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
