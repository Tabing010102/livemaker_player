using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Cinema;
using System.Buffers.Binary;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private void RestoreNativeCinemaTracks(SceneObject item, SaveRecord record)
    {
        if (item.Cinema is null || record.Fields.FirstOrDefault(f => f.Name == "CinemaTracks")?.Value is not SaveRecord group) return;
        for (int i = 0; i < group.Fields.Count; i++)
            foreach (var change in (List<SaveRecord>)group.Fields[i].Value)
            {
                var v = change["Value"];
                ApplyCinemaClipProperty(item, i, (CinemaProperty)change.Get<int>("Property"), v.Storage == SaveStorage.FixedBytes
                    ? BinaryPrimitives.ReadDoubleLittleEndian((byte[])v.Value) : NativeSaveMapper.Value(v));
            }
    }
    private void CaptureNativeCinemaTracks(SceneObject item, SaveRecord record)
    {
        if (record.Fields.FirstOrDefault(f => f.Name == "CinemaTracks")?.Value is not SaveRecord group) return;
        group.Fields.Clear();
        var source = record.Text("Source");
        if (!SaveCinemaTracks.HasTrackStream(source)) return;
        var cinema = item.Cinema;
        int count = cinema?.Timeline.Document.Tracks.Count ?? SaveCinemaTracks.Count(Files, source, Expressions.Encoding.GameEncoding);
        var m = Mapper;
        for (int i = 0; i < count; i++)
            group.Fields.Add(NativeSaveMapper.L(i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                cinema?.ClipOverrides.Where(p => p.Key.Track == i).Select(p => m.Record("ClipOverride", NativeSaveMapper.I("Property", (int)p.Key.Property),
                    SaveCinemaTracks.Storage(p.Key.Property) switch
                    {
                        SaveStorage.Byte => NativeSaveMapper.B("Value", p.Value.AsBool()),
                        SaveStorage.String => m.S("Value", p.Value.AsString()),
                        SaveStorage.FixedBytes => new("Value", SaveStorage.FixedBytes, BitConverter.GetBytes(p.Value.AsFloat()), 8),
                        _ => NativeSaveMapper.I("Value", p.Value.AsInt())
                    })) ?? []));
    }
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
            cinema.Frame = item.Get(PropertyType.PR_REWINDONLOAD).AsBool() ? 0 : Math.Clamp(item.Get(PropertyType.PR_INDEX).AsInt(), 0, Math.Max(0, cinema.Timeline.DurationFrames - 1));
            cinema.Clock.Seek(TimeSpan.FromSeconds(cinema.Frame / 60.0)); cinema.SoundCursor = cinema.Frame;
        }
        if (saved is null && item.Get(PropertyType.PR_MUTEONLOAD).AsBool()) item.Set(PropertyType.PR_VOLUME, 0);
        cinema.LastUpdate = Now;
        EvaluateCinema(item);
        // Rebuild the currently active root tracks; never replay historical starts or completion events.
        SynchronizeCinemaSounds(item);
    }
}
