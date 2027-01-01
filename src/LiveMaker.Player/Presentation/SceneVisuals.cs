using System.Numerics;

namespace LiveMaker.Player.Presentation;

/// <summary>Only values consumed by the renderer. Layouts and images have identity; mutable
/// image pixels are versioned by the producer or explicitly invalidated.</summary>
internal static class SceneVisuals
{
    internal static bool Equal(PresentationList a, PresentationList b)
    {
        if (a.Background != b.Background || a.Items.Count != b.Items.Count) return false;
        for (int i = 0; i < a.Items.Count; i++)
            if (!Equal(a.Items[i], b.Items[i])) return false;
        return true;
    }

    private static bool Equal(PresentationItem a, PresentationItem b)
    {
        if (a.Alpha != b.Alpha || !Same(a.Clip, b.Clip) || !Same(a.Brightness, b.Brightness) || !Same(a.Transform, b.Transform)) return false;
        return (a, b) switch
        {
            (SolidItem x, SolidItem y) => Same(x.Destination, y.Destination) && x.Color == y.Color,
            (TileRunItem x, TileRunItem y) => ReferenceEquals(x.Image, y.Image) && Same(x.First, y.First) && Same(x.Step, y.Step) && Same(x.End, y.End),
            (SpriteItem x, SpriteItem y) => ReferenceEquals(x.Image, y.Image) && x.TextureRevision == y.TextureRevision &&
                Same(x.Destination, y.Destination) && Same(x.Source, y.Source) && Same(x.Rotation, y.Rotation) && Same(x.RotationOrigin, y.RotationOrigin),
            (ParticleBatchItem x, ParticleBatchItem y) => Equal(x.Sprites, y.Sprites),
            (WaveItem x, WaveItem y) => Same(x.Bounds, y.Bounds) && Same(x.Amplitude, y.Amplitude) && Same(x.Wavelength, y.Wavelength) &&
                Same(x.Phase, y.Phase) && Equal(x.Children, y.Children),
            (TextItem x, TextItem y) => ReferenceEquals(x.Layout, y.Layout) && Same(x.Position, y.Position) && Same(x.RevealProgress, y.RevealProgress) &&
                x.HoverLink == y.HoverLink && x.PressedLink == y.PressedLink && x.LinkColor == y.LinkColor && x.HoverLinkColor == y.HoverLinkColor &&
                Equal(x.Opacities, y.Opacities), // FromMessage only affects the snapshot excerpt.
            (CinemaTransitionItem x, CinemaTransitionItem y) => x.NativeType == y.NativeType && Same(x.Progress, y.Progress) && Same(x.Bounds, y.Bounds) &&
                x.Source == y.Source && x.Parameter0 == y.Parameter0 && x.Parameter1 == y.Parameter1 && x.Reverse == y.Reverse &&
                ReferenceEquals(x.Mask, y.Mask) && Same(x.DurationMs, y.DurationMs) && Equal(x.From, y.From) && Equal(x.To, y.To),
            _ => false
        };
    }

    private static bool Equal(IReadOnlyList<ParticleSprite> a, IReadOnlyList<ParticleSprite> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var x = a[i]; var y = b[i];
            if (!ReferenceEquals(x.Image, y.Image) || !Same(x.Destination, y.Destination) || !Same(x.Rotation, y.Rotation)) return false;
        }
        return true;
    }

    private static bool Equal(IReadOnlyList<float>? a, IReadOnlyList<float>? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (!Same(a[i], b[i])) return false;
        return true;
    }

    // Preserve signed zero and NaN payloads, including inside nullable rectangles and transforms.
    private static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    private static bool Same(Vector2 a, Vector2 b) => Same(a.X, b.X) && Same(a.Y, b.Y);
    private static bool Same(RectF? a, RectF? b) => a.HasValue == b.HasValue && (!a.HasValue || Same(a.Value, b.GetValueOrDefault()));
    private static bool Same(RectF a, RectF b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Width, b.Width) && Same(a.Height, b.Height);
    private static bool Same(Matrix3x2 a, Matrix3x2 b) => Same(a.M11, b.M11) && Same(a.M12, b.M12) && Same(a.M21, b.M21) &&
        Same(a.M22, b.M22) && Same(a.M31, b.M31) && Same(a.M32, b.M32);

    // IReadOnlyList can wrap a caller-owned array or list. Freeze its contents only on a redraw;
    // immutable leaf records, layouts and texture storage stay shared.
    internal static PresentationList Snapshot(PresentationList scene, ref bool hasText)
    {
        var items = scene.Items.ToArray();
        for (int i = 0; i < items.Length; i++)
        {
            switch (items[i])
            {
                case TextItem text:
                    hasText = true;
                    if (text.Opacities is { } values) items[i] = text with { Opacities = values.ToArray() };
                    break;
                case ParticleBatchItem batch: items[i] = batch with { Sprites = batch.Sprites.ToArray() }; break;
                case WaveItem wave: items[i] = wave with { Children = Snapshot(wave.Children, ref hasText) }; break;
                case CinemaTransitionItem cinema:
                    items[i] = cinema with { From = Snapshot(cinema.From, ref hasText), To = Snapshot(cinema.To, ref hasText) };
                    break;
            }
        }
        return scene with { Items = items };
    }
}
