using System.Buffers.Binary;
using System.Globalization;
using LiveMaker.Core.Formats.Lcm;

namespace LiveMaker.Core.Cinema;

/// <summary>Random-access, device-independent evaluation of a parsed cinema or motion document.</summary>
public sealed class CinemaTimeline
{
    private readonly long[] starts;
    private readonly long[] durations;
    private readonly int[] roots;
    private readonly bool[] successors;
    private readonly Channels[] first;
    private readonly Channels[] last;
    private readonly CinemaImageInfo?[] images;
    private readonly IReadOnlyDictionary<int, byte[]>[] fields;

    public CinemaDocument Document { get; }
    public long DurationFrames { get; }
    public long RepeatStartFrame { get; }

    public CinemaTimeline(CinemaDocument document, Func<string, CinemaImageInfo?>? imageMetadata = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        int count = document.Tracks.Count;
        starts = new long[count]; durations = new long[count]; roots = new int[count];
        successors = new bool[count]; first = new Channels[count]; last = new Channels[count];
        images = new CinemaImageInfo?[count]; fields = new IReadOnlyDictionary<int, byte[]>[count];
        var cache = new Dictionary<string, CinemaImageInfo?>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            var track = document.Tracks[i];
            fields[i] = ReadFields(track.Content);
            (first[i], last[i]) = ReadChannels(track.Content, fields[i]);
            durations[i] = Math.Max(0, (long)track.Duration * document.TimeUnitMultiplier);
            if (track.Content is CinemaImage image && imageMetadata is not null)
            {
                if (!cache.TryGetValue(image.Source, out var info)) cache[image.Source] = info = imageMetadata(image.Source);
                images[i] = info;
                if (durations[i] == 0 && info is not null) durations[i] = ImagePeriod(info);
            }
            if (track.Content is CinemaEffect { Kind: CinemaTrackKind.Particle, Source: { Length: > 0 } particleSource }
                && !particleSource.EndsWith(".lmt", StringComparison.OrdinalIgnoreCase) && imageMetadata is not null)
            {
                if (!cache.TryGetValue(particleSource, out var info)) cache[particleSource] = info = imageMetadata(particleSource);
                images[i] = info;
            }
            if (track.Previous != -1)
            {
                if ((uint)track.Previous >= count) throw new InvalidDataException("Invalid cinema predecessor.");
                successors[track.Previous] = true;
            }
        }
        // Resolve forward links without recursion. Long authored chains must not exhaust the stack.
        var visited = new byte[count];
        for (int i = 0; i < count; i++)
        {
            var chain = new Stack<int>();
            int index = i;
            while (index != -1 && visited[index] != 2)
            {
                if (visited[index] == 1) throw new InvalidDataException("Cyclic cinema predecessor chain.");
                visited[index] = 1; chain.Push(index); index = document.Tracks[index].Previous;
            }
            while (chain.TryPop(out index))
            {
                int previous = document.Tracks[index].Previous;
                starts[index] = previous == -1
                    ? (long)document.Tracks[index].AuthoredStart * document.TimeUnitMultiplier
                    : checked(starts[previous] + durations[previous]);
                roots[index] = previous == -1 ? index : roots[previous];
                if (previous != -1) first[index] = last[previous];
                visited[index] = 2;
            }
        }
        DurationFrames = count == 0 ? 0 : Math.Max(0, Enumerable.Range(0, count).Max(i => checked(starts[i] + durations[i])));
        RepeatStartFrame = document.RepeatStartFrame >= 0 && document.RepeatStartFrame < DurationFrames
            ? document.RepeatStartFrame : 0;
    }

    public long GetStartFrame(int trackIndex) => starts[trackIndex];
    public long GetDurationFrames(int trackIndex) => durations[trackIndex];

    public CinemaSnapshot Evaluate(TimeSpan elapsed, bool repeat = false) => EvaluateFrame(CinemaPlayback.ToFrame(elapsed), repeat);

    /// <summary>Repeating random access follows unit-frame playback. See CinemaPlayback for native large-step wrapping.</summary>
    public CinemaSnapshot EvaluateFrame(long elapsedFrame, bool repeat = false, bool includeTrails = true)
    {
        var (frame, cycle) = ResolveFrame(elapsedFrame, repeat);
        var elements = new List<CinemaElement>();
        var wipes = new List<CinemaWipeState>();
        var sounds = new Dictionary<int, CinemaSoundState>();
        if (frame >= 0)
        {
            for (int i = 0; i < Document.Tracks.Count; i++)
            {
                if (!IsActive(i, frame)) continue;
                if (Document.Tracks[i].Content is CinemaSound)
                {
                    if (frame < DurationFrames - 1) sounds[roots[i]] = SoundAt(i, frame);
                }
                else if (Document.Tracks[i].Content is CinemaWipe wipe)
                {
                    int surface = SurfaceAt(starts[i]);
                    wipes.Add(new(i, wipe, frame - starts[i], durations[i], surface, surface ^ 1));
                }
                else
                {
                    var element = ElementAt(i, frame);
                    if (includeTrails && element.Pose.BlurSpan > 0) element = element with { Trail = EvaluateTrail(i, frame, element.Pose) };
                    elements.Add(element);
                }
            }
        }
        return new(elapsedFrame, frame, !repeat && elapsedFrame >= DurationFrames, cycle,
            elements.OrderBy(e => e.Priority).ThenBy(e => e.TrackIndex).ToArray(), sounds.Values.ToArray(), wipes) { PrimarySurface = SurfaceAt(frame) };
    }

    /// <summary>Events in (afterFrame, throughFrame]. Use -1 as the initial cursor to include frame zero.</summary>
    public IEnumerable<CinemaSoundEvent> GetSoundEvents(long afterFrame, long throughFrame, bool repeat = false)
    {
        if (throughFrame < afterFrame) throw new ArgumentOutOfRangeException(nameof(throughFrame));
        if (DurationFrames <= 0 || throughFrame < 0) yield break;
        foreach (var soundEvent in EventsForPass(0, 0, afterFrame, throughFrame)) yield return soundEvent;
        if (!repeat || throughFrame < DurationFrames) yield break;
        long period = DurationFrames - RepeatStartFrame;
        long firstCycle = Math.Max(0, (Math.Max(afterFrame, DurationFrames) - DurationFrames) / period);
        long lastCycle = (throughFrame - DurationFrames) / period;
        for (long cycle = firstCycle; cycle <= lastCycle; cycle++)
        {
            long offset = checked(DurationFrames + cycle * period - RepeatStartFrame);
            foreach (var soundEvent in EventsForPass(RepeatStartFrame, offset, afterFrame, throughFrame)) yield return soundEvent;
            if (cycle == long.MaxValue) break;
        }
    }

    private IEnumerable<CinemaSoundEvent> EventsForPass(long passStart, long offset, long after, long through)
    {
        var events = new List<CinemaSoundEvent>();
        foreach (var group in Enumerable.Range(0, roots.Length)
            .Where(i => Document.Tracks[i].Content is CinemaSound).GroupBy(i => roots[i]))
        {
            long start = Math.Max(passStart, group.Min(i => starts[i]));
            long end = Math.Min(DurationFrames - 1, group.Max(i => starts[i] + durations[i]));
            if (end <= start) continue;
            int startTrack = group.Where(i => IsActive(i, start)).DefaultIfEmpty(-1).Last();
            if (startTrack == -1) continue;
            if (offset + start > after && offset + start <= through)
                events.Add(new(offset + start, CinemaSoundEventKind.Start, SoundAt(startTrack, start)));
            int endTrack = group.Where(i => starts[i] < end).OrderBy(i => starts[i]).Last();
            if (offset + end > after && offset + end <= through)
                events.Add(new(offset + end, CinemaSoundEventKind.Stop, SoundAt(endTrack, end)));
        }
        return events.OrderBy(e => e.AtFrame).ThenBy(e => e.Kind).ThenBy(e => e.Sound.RootTrackIndex);
    }

    internal (long Frame, long Cycle) ResolveFrame(long elapsed, bool repeat)
    {
        if (elapsed < 0 || DurationFrames <= 0) return (-1, 0);
        if (elapsed < DurationFrames) return (elapsed, 0);
        if (!repeat) return (DurationFrames - 1, 0);
        long period = DurationFrames - RepeatStartFrame;
        return (RepeatStartFrame + (elapsed - DurationFrames) % period, 1 + (elapsed - DurationFrames) / period);
    }

    internal CinemaElement? LastMotionElement(long frame, long minimumAppliedFrame = 0)
    {
        // Native motion writes one host, in file order; gaps retain the last applied host state.
        int selected = -1; long latest = -1;
        for (int i = 0; i < starts.Length; i++)
        {
            if (Document.Tracks[i].Content is CinemaSound or CinemaWipe || durations[i] <= 0 || starts[i] > frame) continue;
            long applied = Math.Min(frame, starts[i] + durations[i] - 1);
            if (applied < minimumAppliedFrame) continue;
            if (applied >= latest) { latest = applied; selected = i; }
        }
        return selected == -1 ? null : ElementAt(selected, latest);
    }

    private bool IsActive(int index, long frame) => frame >= starts[index] && frame - starts[index] < durations[index];

    private CinemaSoundState SoundAt(int index, long frame)
    {
        var content = (CinemaSound)Document.Tracks[index].Content;
        var rootContent = Document.Tracks[roots[index]].Content as CinemaSound ?? content;
        int volume0 = first[index].Volume, volume1 = last[index].Volume;
        if (Document.Version <= 107) { volume0 = volume0 / 10 + 1000; volume1 = volume1 / 10 + 1000; }
        return new(index, roots[index], rootContent.Source, frame - starts[roots[index]],
            Int(index, frame, volume0, volume1, content.VolumeCurve),
            Int(index, frame, first[index].Pan, last[index].Pan, content.PanCurve));
    }

    private CinemaElement ElementAt(int index, long frame)
    {
        var track = Document.Tracks[index];
        var a = first[index]; var b = last[index]; var f = fields[index];
        var transform = Transform(track.Content);
        byte cx = transform?.PositionCurveX ?? Byte(f, 64), cy = transform?.PositionCurveY ?? Byte(f, 65);
        var position = Point(index, frame, a.Position, b.Position, cx, cy);
        var pivot = transform?.Pivot ?? default;
        double sx = Real(index, frame, a.ScaleX, b.ScaleX, transform?.ScaleCurveX ?? 0);
        double sy = Real(index, frame, a.ScaleY, b.ScaleY, transform?.ScaleCurveY ?? 0);
        double rotation = Real(index, frame, a.Rotation, b.Rotation, transform?.RotationCurve ?? 0);
        var opacity = CinemaBlend.FromInterpolatedOpacity(Int(index, frame,
            a.Opacity == 0 ? 255 : a.Opacity, b.Opacity == 0 ? 255 : b.Opacity));
        byte ccx = transform?.ClipCurveX ?? Byte(f, 116), ccy = transform?.ClipCurveY ?? Byte(f, 117);
        if (track.Kind == CinemaTrackKind.Tile && Document.Version >= 101) { ccx = Byte(f, 176); ccy = Byte(f, 177); }
        var clipSize = Point(index, frame, a.ClipSize, b.ClipSize, ccx, ccy);
        var clipOrigin = Point(index, frame, a.ClipOrigin, b.ClipOrigin, ccx, ccy);
        CinemaRectangle? clip = clipSize.X > 0 && clipSize.Y > 0 ? new(clipOrigin.X, clipOrigin.Y, clipSize.X, clipSize.Y) : null;
        var extension = Point(index, frame, a.Extension, b.Extension);
        CinemaElementContent result;
        if (track.Content is CinemaImage image)
        {
            var info = images[index];
            int frameIndex = SelectImageFrame(index, frame - starts[index]);
            var imageFrame = info is { Frames.Count: > 0 } ? info.Frames[frameIndex] : null;
            if (imageFrame is not null) pivot = new(pivot.X - imageFrame.Origin.X, pivot.Y - imageFrame.Origin.Y);
            CinemaTileState? tile = null;
            if (track.Kind == CinemaTrackKind.Tile)
            {
                var size = RectSize(index, frame, a, b, cx, cy);
                tile = new(size.X, size.Y, Point(index, frame, a.Scroll, b.Scroll, Byte(f, 256), Byte(f, 257)),
                    new(Field(f, 260), Field(f, 264)));
            }
            result = new CinemaImageState(image.Source, frameIndex, imageFrame is not null,
                imageFrame?.Width ?? 0, imageFrame?.Height ?? 0, tile);
        }
        else if (track.Content is CinemaText text) result = new CinemaTextState(text);
        else if (track.Content is CinemaEffect { Kind: CinemaTrackKind.Box })
        {
            var size = RectSize(index, frame, a, b, cx, cy);
            result = new CinemaBoxState(size.X, size.Y, Color(index, frame, a.Color, b.Color),
                Int(index, frame, a.BorderWidth, b.BorderWidth), Color(index, frame, a.BorderColor, b.BorderColor));
        }
        else
        {
            var effect = (CinemaEffect)track.Content;
            var size = RectSize(index, frame, a, b, cx, cy);
            var previousFields = track.Previous >= 0 ? fields[track.Previous] : f;
            int Range(int start, int end, byte curve = 0) => Int(index, frame, Field(previousFields, track.Previous >= 0 ? end : start), Field(f, end), curve);
            static double RealField(IReadOnlyDictionary<int, byte[]> values, int offset) => values.TryGetValue(offset, out var bytes) && bytes.Length == 8 ? BinaryPrimitives.ReadDoubleLittleEndian(bytes) : 0;
            double RealRange(int start, int end, byte curve = 0) => Real(index, frame, RealField(previousFields, track.Previous >= 0 ? end : start), RealField(f, end), curve);
            if (effect.Kind == CinemaTrackKind.Fire)
            {
                sx = RealRange(128, 144, Byte(f, 160)); sy = RealRange(136, 152, Byte(f, 161));
                result = new CinemaProceduralState(effect, frame - starts[index], size) { Power = Field(f, 164) };
            }
            else
            {
                int delayRange = Range(156, 160);
                var particleImage = images[index];
                bool repeatedImage = Document.Version >= 112 ? Byte(f, 248) != 0 : effect.Source?.EndsWith(".lmt", StringComparison.OrdinalIgnoreCase) == true;
                result = new CinemaProceduralState(effect, frame - starts[index], size)
                {
                    Particle = new(size.X, size.Y, (Vm.ParticleMotion)Byte(f, 144), RealRange(200, 208), RealRange(216, 224), RealRange(232, 240),
                        ImageWidth: particleImage?.Frames.FirstOrDefault()?.Width ?? 8, ImageHeight: particleImage?.Frames.FirstOrDefault()?.Height ?? 8,
                        ImageDurationMs: !repeatedImage && particleImage is { Frames.Count: > 1 } ? particleImage.Frames.Sum(i => (long)Math.Max(1, i.DelayMilliseconds)) : 0),
                    LeadTimeMs = Math.Max(0, Field(f, 140)), RepeatedImage = repeatedImage,
                    Delay = Range(148, 152) - delayRange / 2, DelayRange = delayRange,
                    Appear = new(Range(164, 172, Byte(f, 196)), Range(168, 176, Byte(f, 197))), AppearRange = new(Range(180, 188), Range(184, 192))
                };
            }
        }
        var pose = new CinemaPose(position, pivot, sx, sy, rotation, track.FlipX, track.FlipY, opacity, clip, extension);
        return new(index, roots[index], track.Priority, SurfaceAt(starts[index]) ^ (track.OppositeSurface ? 1 : 0),
            frame - starts[index], pose, result);
    }

    public IReadOnlyList<CinemaElement> EvaluateTrail(int index, long frame, CinemaPose pose)
    {
        int span = Math.Clamp((int)Math.Ceiling(pose.BlurDelay * 60.0 / 1000), 0, 6000);
        int delay = Math.Max(1, (int)Math.Round(pose.BlurSpan * 60.0 / 1000));
        var history = new List<CinemaElement>();
        for (int age = delay; age <= span && history.Count < 128; age += delay)
        {
            long at = frame - age;
            for (int i = index; i >= 0; i = Document.Tracks[i].Previous)
                if (IsActive(i, at))
                {
                    var sample = ElementAt(i, at); long alpha = sample.Pose.Blend.NativeAlpha;
                    double strength = (1 - age / (double)(span + 1)) / 2;
                    alpha = alpha > 255 ? 256 + (long)((alpha - 256) * strength) : (long)(alpha * strength);
                    history.Add(sample with { Pose = sample.Pose with { Blend = new(alpha, alpha > 255 ? CinemaBlendMode.Additive : CinemaBlendMode.Alpha, alpha > 255 ? alpha - 256 : alpha), ExtensionValues = default } });
                    break;
                }
        }
        history.Reverse(); return history;
    }

    private CinemaPoint RectSize(int i, long frame, Channels a, Channels b, byte cx, byte cy)
    {
        // Native interpolates the inclusive right/bottom edges separately, not the width alone.
        var origin = Point(i, frame, a.Position, b.Position, cx, cy);
        int right = Int(i, frame, a.Position.X + a.Size.X - 1, b.Position.X + b.Size.X - 1, cx);
        int bottom = Int(i, frame, a.Position.Y + a.Size.Y - 1, b.Position.Y + b.Size.Y - 1, cy);
        return new(right - origin.X + 1, bottom - origin.Y + 1);
    }

    private int SurfaceAt(long start)
    {
        int result = 0;
        for (int i = 0; i < starts.Length; i++)
            if (Document.Tracks[i].Kind == CinemaTrackKind.Wipe && starts[i] + durations[i] - 1 <= start) result ^= 1;
        return result;
    }

    private int SelectImageFrame(int index, long localFrame)
    {
        var info = images[index];
        if (info is not { Frames.Count: > 0 }) return 0;
        long time = localFrame % Math.Max(1, ImagePeriod(info));
        for (int i = 0; i < info.Frames.Count; i++)
        {
            time -= FrameDelay(info.Frames[i]);
            if (time < 0) return i;
        }
        return info.Frames.Count - 1;
    }

    private static long FrameDelay(CinemaImageFrameInfo frame) => Math.Max(1,
        (long)Math.Round(frame.DelayMilliseconds * 60.0 / 1000, MidpointRounding.ToEven));
    private static long ImagePeriod(CinemaImageInfo image) => image.Frames.Sum(FrameDelay);
    private int Int(int i, long frame, int a, int b, byte curve = 0) =>
        CinemaInterpolation.Integer(a, b, frame - starts[i], durations[i], successors[i], curve);
    private double Real(int i, long frame, double a, double b, byte curve = 0) =>
        CinemaInterpolation.Real(a, b, frame - starts[i], durations[i], successors[i], curve);
    private CinemaPoint Point(int i, long frame, CinemaPoint a, CinemaPoint b, byte cx = 0, byte cy = 0) =>
        new(Int(i, frame, a.X, b.X, cx), Int(i, frame, a.Y, b.Y, cy));
    private int Color(int i, long frame, int a, int b) => Int(i, frame, a & 255, b & 255)
        | Int(i, frame, (a >> 8) & 255, (b >> 8) & 255) << 8 | Int(i, frame, (a >> 16) & 255, (b >> 16) & 255) << 16;

    private static CinemaTransform? Transform(CinemaContent content) => content switch
    {
        CinemaImage image => image.Transform, CinemaText text => text.Transform, _ => null,
    };

    private static IReadOnlyDictionary<int, byte[]> ReadFields(CinemaContent content)
    {
        var source = content switch { CinemaEffect e => e.Fields, CinemaImage i => i.TileFields, _ => [] };
        return source.ToDictionary(f => int.Parse(f.Name.AsSpan(6), NumberStyles.HexNumber, CultureInfo.InvariantCulture), f => f.Bytes);
    }
    private static int Field(IReadOnlyDictionary<int, byte[]> f, int offset) =>
        f.TryGetValue(offset, out var bytes) && bytes.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(bytes) : 0;
    private static byte Byte(IReadOnlyDictionary<int, byte[]> f, int offset) =>
        f.TryGetValue(offset, out var bytes) && bytes.Length > 0 ? bytes[0] : (byte)0;
    private static CinemaPoint FieldPoint(IReadOnlyDictionary<int, byte[]> f, int offset) =>
        f.TryGetValue(offset, out var bytes) && bytes.Length >= 8
            ? new(BinaryPrimitives.ReadInt32LittleEndian(bytes), BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4))) : default;

    private static (Channels First, Channels Last) ReadChannels(CinemaContent content, IReadOnlyDictionary<int, byte[]> f)
    {
        var a = new Channels(); var b = new Channels();
        if (Transform(content) is { } t)
        {
            a = a with { Position = t.Position.Start, ScaleX = t.ScaleX.Start, ScaleY = t.ScaleY.Start,
                Rotation = t.Rotation.Start, Opacity = t.Opacity.Start, ClipOrigin = t.ClipOrigin.Start,
                ClipSize = t.ClipSize.Start, Extension = t.ExtraPosition.Start };
            b = b with { Position = t.Position.End, ScaleX = t.ScaleX.End, ScaleY = t.ScaleY.End,
                Rotation = t.Rotation.End, Opacity = t.Opacity.End, ClipOrigin = t.ClipOrigin.End,
                ClipSize = t.ClipSize.End, Extension = t.ExtraPosition.End };
            if (content is CinemaImage { TileFields.Count: > 0 })
            {
                a = a with { Size = new(Field(f, 224), Field(f, 228)), Scroll = new(Field(f, 240), Field(f, 244)),
                    ClipOrigin = FieldPoint(f, 144), ClipSize = FieldPoint(f, 160) };
                b = b with { Size = new(Field(f, 232), Field(f, 236)), Scroll = new(Field(f, 248), Field(f, 252)),
                    ClipOrigin = FieldPoint(f, 152), ClipSize = FieldPoint(f, 168) };
            }
        }
        else if (content is CinemaEffect effect)
        {
            a = a with { Position = FieldPoint(f, 56), Size = new(Field(f, 68), Field(f, 72)),
                ClipOrigin = FieldPoint(f, 84), ClipSize = FieldPoint(f, 100) };
            b = b with { Position = FieldPoint(f, 48), Size = new(Field(f, 76), Field(f, 80)),
                ClipOrigin = FieldPoint(f, 92), ClipSize = FieldPoint(f, 108) };
            if (effect.Kind == CinemaTrackKind.Particle)
            { a = a with { Opacity = Field(f, 128) }; b = b with { Opacity = Field(f, 132) }; }
            if (effect.Kind == CinemaTrackKind.Box)
            {
                a = a with { Opacity = Field(f, 128), Color = Field(f, 136), BorderWidth = Field(f, 144),
                    BorderColor = Field(f, 152), Extension = new(Field(f, 160), Field(f, 168)) };
                b = b with { Opacity = Field(f, 132), Color = Field(f, 140), BorderWidth = Field(f, 148),
                    BorderColor = Field(f, 156), Extension = new(Field(f, 164), Field(f, 172)) };
            }
        }
        else if (content is CinemaSound sound)
        {
            a = a with { Volume = sound.Volume.Start, Pan = sound.Pan.Start };
            b = b with { Volume = sound.Volume.End, Pan = sound.Pan.End };
        }
        return (a, b);
    }

    private sealed record Channels
    {
        public CinemaPoint Position { get; init; }
        public CinemaPoint Size { get; init; }
        public CinemaPoint Scroll { get; init; }
        public double ScaleX { get; init; } = 1;
        public double ScaleY { get; init; } = 1;
        public double Rotation { get; init; }
        public int Opacity { get; init; }
        public CinemaPoint ClipOrigin { get; init; }
        public CinemaPoint ClipSize { get; init; }
        public CinemaPoint Extension { get; init; }
        public int Color { get; init; }
        public int BorderWidth { get; init; }
        public int BorderColor { get; init; }
        public int Volume { get; init; }
        public int Pan { get; init; }
    }
}
