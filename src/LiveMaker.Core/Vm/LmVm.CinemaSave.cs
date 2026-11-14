using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private static SavedCinema? CaptureCinema(SceneCinema? cinema) => cinema is null ? null : new(
        cinema.Clock.Position.Ticks, cinema.Frame, cinema.Clock.IsComplete, cinema.HasLooped,
        cinema.Anchor.X, cinema.Anchor.Y, cinema.SoundCursor)
    {
        Effects = cinema.Effects?.Capture(),
        ClipProperties = cinema.ClipOverrides.Select(p => new SavedCinemaProperty(p.Key.Track, p.Key.Property, SavedValue.From(p.Value))).ToArray()
    };

    private void RestoreCinema(SceneObject item, SavedCinema? saved)
    {
        if (item.Cinema is not { } cinema) return;
        StopCinemaSounds(item);
        cinema.Clock.Repeat = item.Get(PropertyType.PR_REPEAT).AsBool(); cinema.Clock.Paused = CinemaPaused(item);
        if (saved is not null)
        {
            foreach (var property in saved.ClipProperties) ApplyCinemaClipProperty(item, property.Track, property.Property, property.Value.Value());
            cinema.Clock.Restore(TimeSpan.FromTicks(Math.Max(0, saved.PositionTicks)), saved.Complete);
            cinema.Frame = Math.Clamp(saved.Frame, -1, Math.Max(-1, cinema.Timeline.DurationFrames - 1));
            cinema.HasLooped = saved.HasLooped; cinema.Anchor = new(saved.AnchorX, saved.AnchorY);
            cinema.SoundCursor = saved.SoundCursor;
            if (saved.Effects is { } effects) { cinema.Effects = new(effects.Seed); cinema.Effects.Restore(effects); }
        }
        else if (cinema.Motion is null)
        {
            cinema.Frame = Math.Clamp(item.Get(PropertyType.PR_INDEX).AsInt(), 0, Math.Max(0, cinema.Timeline.DurationFrames - 1));
            cinema.Clock.Seek(TimeSpan.FromSeconds(cinema.Frame / 60.0)); cinema.SoundCursor = cinema.Frame;
        }
        cinema.LastUpdate = Now;
        EvaluateCinema(item);
        // Rebuild the currently active root tracks; never replay historical starts or completion events.
        SynchronizeCinemaSounds(item);
    }
}
