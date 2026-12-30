using LiveMaker.Core.Cinema;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private readonly Dictionary<string, CinemaTimeline> cinemaTimelines = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CinemaImageInfo?> cinemaImages = new(StringComparer.OrdinalIgnoreCase);

    private void LoadCinema(SceneObject item, string source, byte[] bytes)
    {
        bool dynamic = source.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || source.StartsWith("save:", StringComparison.OrdinalIgnoreCase);
        if (dynamic || !cinemaTimelines.TryGetValue(source, out var timeline))
        {
            var document = bytes.AsSpan().StartsWith("LiveMotion"u8) ? LmtReader.Read(bytes, Expressions.Encoding.GameEncoding) : LcmReader.Read(bytes, Expressions.Encoding.GameEncoding);
            var origin = Location ?? item.Origin;
            timeline = new(document, path =>
            {
                var resolved = SceneCinema.ResolveResource(source, path); RecordResourceRequest(resolved, origin);
                return CinemaImageMetadata(resolved);
            });
            if (!dynamic) cinemaTimelines[source] = timeline;
        }
        item.Cinema = new(source, timeline, Now)
        {
            Anchor = new(item.Get(PropertyType.PR_LEFT).AsInt(), item.Get(PropertyType.PR_TOP).AsInt())
        };
        if (timeline.Document.Tracks.Any(t => t.Kind is CinemaTrackKind.Particle or CinemaTrackKind.Fire))
            item.Cinema.Effects = new(Expressions.Functions.RandomState ^ unchecked((uint)item.Order * 2654435761U));
        item.Set(PropertyType.PR_ORIGWIDTH, timeline.Document.Width); item.Set(PropertyType.PR_ORIGHEIGHT, timeline.Document.Height);
        item.Set(PropertyType.PR_WIDTH, timeline.Document.Width); item.Set(PropertyType.PR_HEIGHT, timeline.Document.Height);
        item.Set(PropertyType.PR_COUNT, (int)timeline.DurationFrames);
        EvaluateCinema(item);
    }

    private CinemaImageInfo? CinemaImageMetadata(string source)
    {
        bool dynamic = source.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || source.StartsWith("save:", StringComparison.OrdinalIgnoreCase);
        CinemaImageInfo? info;
        if (!dynamic && cinemaImages.TryGetValue(source, out info)) return info;
        if (Files?.Exists(source) != true) { ReportMissingResource(source); return new([new(8, 8, 0)]); }
        var bytes = Files.ReadAllBytes(source);
        if (bytes.AsSpan().StartsWith("Gale"u8))
        {
            var gal = GalDecoder.ReadMetadata(bytes, Expressions.Encoding.GameEncoding);
            info = new(gal.Frames.Select(f => new CinemaImageFrameInfo(f.Width, f.Height, f.DelayMilliseconds)).ToArray());
        }
        else
        {
            var image = StandardImageCodec.Decode(bytes); info = new([new(image.Width, image.Height, 0)]);
        }
        if (!dynamic) cinemaImages[source] = info;
        return info;
    }

    private void SetCinemaProperty(SceneObject item, PropertyType property, LmValue value)
    {
        if (item.Cinema is not { } cinema) return;
        if (property is PropertyType.PR_LEFT or PropertyType.PR_TOP)
        {
            cinema.Anchor = property == PropertyType.PR_LEFT ? cinema.Anchor with { X = value.AsInt() } : cinema.Anchor with { Y = value.AsInt() };
            EvaluateCinema(item);
        }
        if (property == PropertyType.PR_INDEX && cinema.Motion is null)
        {
            StopCinemaSounds(item); cinema.HasLooped = false;
            cinema.Frame = Math.Clamp(value.AsInt(), 0, Math.Max(0, cinema.Timeline.DurationFrames - 1));
            cinema.Clock.Seek(TimeSpan.FromSeconds(cinema.Frame / 60.0)); cinema.LastUpdate = Now;
            cinema.SoundCursor = cinema.Frame;
            EvaluateCinema(item); SynchronizeCinemaSounds(item);
        }
        if (property is PropertyType.PR_PAUSED or PropertyType.PR_ANIPAUSED or PropertyType.PR_REPEAT)
        {
            cinema.Clock.Paused = CinemaPaused(item); cinema.Clock.Repeat = item.Get(PropertyType.PR_REPEAT).AsBool();
            cinema.LastUpdate = Now;
            foreach (var sound in cinema.Sounds.Values) Audio.SetPaused(sound, cinema.Clock.Paused, Now);
        }
        if (property is PropertyType.PR_VOLUME or PropertyType.PR_BALANCE) SynchronizeCinemaSounds(item);
    }

    private bool CinemaPaused(SceneObject item) => item.Get(PropertyType.PR_PAUSED).AsBool()
        || item.Get(PropertyType.PR_ANIPAUSED).AsBool() || Scene.InCabinet(item);

    private void RefreshCinemaPause(SceneObject item)
    {
        if (item.Cinema is { } cinema)
        {
            bool paused = CinemaPaused(item);
            if (paused != cinema.Clock.Paused) { cinema.Clock.Paused = paused; cinema.LastUpdate = Now; }
            foreach (var name in cinema.Sounds.Values) Audio.SetPaused(name, paused, Now);
        }
        if (item.PreviewSelection is { } selection)
        {
            RefreshClip(selection.Image); RefreshClip(selection.Overlay);
            void RefreshClip(PreviewClip? clip)
            {
                if (clip?.Animation is not { Cinema: { } preview } animation) return;
                animation.Set(PropertyType.PR_PAUSED, CinemaPaused(item));
                RefreshCinemaPause(animation); preview.LastUpdate = Now;
            }
        }
        foreach (var control in item.MenuItems.Select(i => i.Animation).Prepend(item.Control.Animation))
            if (control.MotionOwner is { } motion)
            {
                motion.Set(PropertyType.PR_PAUSED, CinemaPaused(item)); RefreshCinemaPause(motion);
            }
    }

    private void RestartCinema(SceneObject item)
    {
        var cinema = item.Cinema!;
        StopCinemaSounds(item); cinema.Clock.Seek(TimeSpan.Zero); cinema.Frame = 0;
        cinema.LastUpdate = Now; cinema.SoundCursor = -1; cinema.HasLooped = false;
        item.Set(PropertyType.PR_ANIPAUSED, false);
        UpdateCinema(item);
    }

    private void UpdateCinema(SceneObject item)
    {
        if (item.Cinema is not { } cinema) return;
        bool complete = cinema.Clock.IsComplete;
        cinema.Clock.Paused = CinemaPaused(item); cinema.Clock.Repeat = item.Get(PropertyType.PR_REPEAT).AsBool();
        var delta = TimeSpan.FromMilliseconds(Now - cinema.LastUpdate);
        long through = CinemaPlayback.ToFrame(cinema.Clock.Position + (cinema.Clock.Paused || complete ? TimeSpan.Zero : delta));
        cinema.Frame = cinema.Clock.Advance(delta, cinema.Timeline); cinema.LastUpdate = Now;
        if (!cinema.Clock.Paused)
        {
            foreach (var cue in cinema.Timeline.GetSoundEvents(cinema.SoundCursor, Math.Max(cinema.SoundCursor, Math.Min(through, cinema.Timeline.DurationFrames))))
                ApplyCinemaSound(item, cue);
            if (cinema.Clock.Repeat && through >= cinema.Timeline.DurationFrames && cinema.Timeline.DurationFrames > 0)
            {
                cinema.HasLooped = true; StopCinemaSounds(item);
                foreach (var cue in cinema.Timeline.GetSoundEvents(cinema.Timeline.DurationFrames - 1,
                    cinema.Timeline.DurationFrames + cinema.Frame - cinema.Timeline.RepeatStartFrame, repeat: true)) ApplyCinemaSound(item, cue);
            }
            cinema.SoundCursor = cinema.Frame;
        }
        EvaluateCinema(item); SynchronizeCinemaSounds(item);
        if (!complete && cinema.Clock.IsComplete)
        {
            if (item.Get(PropertyType.PR_AUTOSCRAP).AsBool()) Scene.Delete(item.Name);
            else QueueObjectEvent(item, PropertyType.PR_ONPLAYEND);
        }
    }

    private void EvaluateCinema(SceneObject item)
    {
        var cinema = item.Cinema!;
        cinema.Snapshot = cinema.Timeline.EvaluateFrame(cinema.Frame) with { IsComplete = cinema.Clock.IsComplete };
        cinema.Effects?.Evaluate(cinema.Timeline, cinema.Frame,
            source => (ParticleMotionTimeline(cinema.ResolveResource(source))?.DurationFrames ?? 0) * 1000 / 60);
        if (cinema.Motion is null) return;
        long elapsed = cinema.HasLooped ? cinema.Timeline.DurationFrames + cinema.Frame - cinema.Timeline.RepeatStartFrame : cinema.Frame;
        var kind = item.Kind switch { SceneObjectKind.Box => MotionHostKind.Box, SceneObjectKind.Tile => MotionHostKind.Tile,
            SceneObjectKind.Button => MotionHostKind.Button, SceneObjectKind.Caption or SceneObjectKind.Message or SceneObjectKind.Edit => MotionHostKind.Text, _ => MotionHostKind.Image };
        cinema.MotionState = cinema.Motion.EvaluateFrame(elapsed, cinema.Anchor, repeat: cinema.Clock.Repeat, kind: kind, hostPriority: item.Get(PropertyType.PR_PRIORITY).AsInt())
            with { IsComplete = cinema.Clock.IsComplete };
        if (cinema.MotionState.Element is not { } element) return;
        var pose = element.Pose;
        item.Set(PropertyType.PR_LEFT, pose.Position.X); item.Set(PropertyType.PR_TOP, pose.Position.Y);
        item.Set(PropertyType.PR_ALPHA, (int)Math.Min(int.MaxValue, pose.Blend.NativeAlpha));
        item.Set(PropertyType.PR_OFFSETX, pose.Pivot.X); item.Set(PropertyType.PR_OFFSETY, pose.Pivot.Y);
        item.Set(PropertyType.PR_CLIPLEFT, pose.Clip?.X ?? 0); item.Set(PropertyType.PR_CLIPTOP, pose.Clip?.Y ?? 0);
        item.Set(PropertyType.PR_CLIPWIDTH, pose.Clip?.Width ?? 0); item.Set(PropertyType.PR_CLIPHEIGHT, pose.Clip?.Height ?? 0);
        if (cinema.MotionState.OwnedProperties.HasFlag(MotionOwnedProperties.Scale))
        {
            item.Set(PropertyType.PR_FLOATZOOMX, pose.ScaleX); item.Set(PropertyType.PR_FLOATZOOMY, pose.ScaleY);
            item.Set(PropertyType.PR_ZOOMX, (int)(pose.ScaleX * 256)); item.Set(PropertyType.PR_ZOOMY, (int)(pose.ScaleY * 256));
        }
        if (cinema.MotionState.OwnedProperties.HasFlag(MotionOwnedProperties.Rotation))
        {
            item.Set(PropertyType.PR_ANGLE, (int)Math.Round(pose.RotationDegrees * 256 / 360));
            item.Set(PropertyType.PR_FLOATANGLE, pose.RotationDegrees * Math.PI / 180);
        }
        if (cinema.MotionState.OwnedProperties.HasFlag(MotionOwnedProperties.Brightness)) item.Set(PropertyType.PR_BRIGHTNESS, 255);
        if (cinema.MotionState.OwnedProperties.HasFlag(MotionOwnedProperties.ZoomedCoordinates)) item.Set(PropertyType.PR_POSZOOMED, false);
        if (cinema.MotionState.OwnedProperties.HasFlag(MotionOwnedProperties.Flip))
        { item.Set(PropertyType.PR_FLIPH, pose.FlipX); item.Set(PropertyType.PR_FLIPV, pose.FlipY); }
        if (element.Content is CinemaTextState words && kind == MotionHostKind.Text)
        {
            item.Set(PropertyType.PR_TEXT, words.Style.Text); item.Set(PropertyType.PR_FONTNAME, words.Style.FontName);
            item.Set(PropertyType.PR_FONTHEIGHT, words.Style.FontSize); item.Set(PropertyType.PR_FONTCOLOR, words.Style.Color);
            item.Set(PropertyType.PR_FONTSTYLE, words.Style.FontStyle); item.Set(PropertyType.PR_ANTIALIAS, words.Style.Antialias);
        }
        if (element.Content is CinemaImageState image && kind == MotionHostKind.Image) item.Set(PropertyType.PR_INDEX, image.FrameIndex);
        if (element.Content is CinemaBoxState box)
        {
            item.Set(PropertyType.PR_WIDTH, box.Width); item.Set(PropertyType.PR_HEIGHT, box.Height); item.Set(PropertyType.PR_COLOR, box.Color);
            item.Set(PropertyType.PR_BORDERWIDTH, box.BorderWidth); item.Set(PropertyType.PR_BORDERCOLOR, box.BorderColor);
        }
        if (element.Content is CinemaImageState { Tile: { } tile } && kind == MotionHostKind.Tile)
        {
            item.Set(PropertyType.PR_WIDTH, tile.Width); item.Set(PropertyType.PR_HEIGHT, tile.Height);
            item.Set(PropertyType.PR_SCROLLX, tile.Scroll.X); item.Set(PropertyType.PR_SCROLLY, tile.Scroll.Y);
            item.Set(PropertyType.PR_DISTANCEX, tile.Spacing.X); item.Set(PropertyType.PR_DISTANCEY, tile.Spacing.Y);
        }
    }

    private void StopCinemaSounds(SceneObject item)
    {
        if (item.Cinema is not { } cinema) return;
        foreach (var name in cinema.Sounds.Values) Audio.Stop(name);
        cinema.Sounds.Clear();
    }

    private void ApplyCinemaSound(SceneObject item, CinemaSoundEvent cue)
    {
        var cinema = item.Cinema!;
        if (cue.Kind == CinemaSoundEventKind.Start) StartCinemaSound(item, cue.Sound);
        else if (cinema.Sounds.Remove(cue.Sound.RootTrackIndex, out var name)) Audio.Stop(name);
    }

    private void StartCinemaSound(SceneObject item, CinemaSoundState sound)
    {
        var cinema = item.Cinema!;
        if (cinema.Sounds.ContainsKey(sound.RootTrackIndex)) return;
        string source = cinema.ResolveResource(sound.Source);
        if (Files?.Exists(source) != true) { ReportUnimplemented("resource", source); return; }
        string name = $"\0cinema:{item.Order}:{sound.RootTrackIndex}";
        Audio.Load(name, source, Files.ReadAllBytes(source), Now);
        ApplyCinemaVolume(item, name, sound);
        Audio.Play(name, false, Now);
        Audio.Seek(name, sound.PositionFrames * 1000.0 / 60, Now);
        cinema.Sounds[sound.RootTrackIndex] = name;
    }

    private void ApplyCinemaVolume(SceneObject item, string name, CinemaSoundState sound) =>
        Audio.SetVolume(name, sound.Volume * item.Get(PropertyType.PR_VOLUME).AsFloat() / 1000000, sound.Pan / 10000.0);

    private void SynchronizeCinemaSounds(SceneObject item)
    {
        var cinema = item.Cinema!;
        var active = cinema.Snapshot.Sounds;
        foreach (var key in cinema.Sounds.Keys.Where(k => !active.Any(s => s.RootTrackIndex == k)).ToArray())
        { Audio.Stop(cinema.Sounds[key]); cinema.Sounds.Remove(key); }
        foreach (var sound in active)
        {
            StartCinemaSound(item, sound);
            if (!cinema.Sounds.TryGetValue(sound.RootTrackIndex, out var name)) continue;
            // SetVolume would replace MovieStop's active fade envelope.
            if (!mediaStops.ContainsKey(item.Name)) ApplyCinemaVolume(item, name, sound);
            Audio.SetPaused(name, cinema.Clock.Paused, Now);
            // Newly started/seeked tracks and large VM steps must agree with the virtual movie position.
            double position = sound.PositionFrames * 1000.0 / 60;
            if (Math.Abs(Audio.GetPlayback(name).PositionMs - position) > 34) Audio.Seek(name, position, Now);
        }
    }
}
