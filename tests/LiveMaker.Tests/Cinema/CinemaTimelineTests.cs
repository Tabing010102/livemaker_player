using LiveMaker.Core.Cinema;
using LiveMaker.Core.Formats.Lcm;
using Track = LiveMaker.Tests.Cinema.CinemaFixture.Track;

namespace LiveMaker.Tests.Cinema;

public sealed class CinemaTimelineTests
{
    [Fact]
    public void NativeIntegerAndRealCurvesHaveDistinctDenominatorsAndExactEndpoints()
    {
        Assert.Equal(50, CinemaInterpolation.Integer(0, 100, 2, 5));
        Assert.Equal(40, CinemaInterpolation.Real(0, 100, 2, 5));
        Assert.Equal(40, CinemaInterpolation.Integer(0, 100, 2, 5, true));
        Assert.Equal(100, CinemaInterpolation.Real(0, 100, 4, 5));
        Assert.Equal(100, CinemaInterpolation.Integer(0, 100, 5, 5, true));
        Assert.Equal(41, CinemaInterpolation.Integer(0, 100, 2, 5, false, 1));
        Assert.Equal(59, CinemaInterpolation.Integer(0, 100, 2, 5, false, 2));
        Assert.Equal(0, CinemaInterpolation.Integer(0, 100, 0, 1));
        Assert.Equal(67, CinemaInterpolation.Integer(100, 0, 1, 4));
        Assert.Equal(59, CinemaInterpolation.Integer(0, 100, 2, 5, false, 255));
    }

    [Fact]
    public void ForwardPredecessorOverridesAuthoredTimeAndStartValues()
    {
        var a = CinemaFixture.Transform with { Position = new(new(0, 0), new(100, 20)), Opacity = new(1, 255) };
        var b = a with { Position = new(new(-999, -999), new(200, 40)), Opacity = new(900, 1) };
        var timeline = new CinemaTimeline(CinemaFixture.Document(
            new(CinemaFixture.Image(b), 3, 1, 123), new(CinemaFixture.Image(a), 3)));
        Assert.Equal(3, timeline.GetStartFrame(0)); Assert.Equal(6, timeline.DurationFrames);
        Assert.Equal(66, Assert.Single(timeline.EvaluateFrame(2).Elements).Pose.Position.X);
        Assert.Equal(new CinemaPoint(100, 20), Assert.Single(timeline.EvaluateFrame(3).Elements).Pose.Position);
        Assert.Equal(255, Assert.Single(timeline.EvaluateFrame(3).Elements).Pose.Blend.NativeAlpha);
        Assert.Equal(1, Assert.Single(timeline.EvaluateFrame(5).Elements).Pose.Blend.NativeAlpha);
    }

    [Fact]
    public void OpacityZeroDefaultsBeforeLinearInterpolationAndNegativeValuesEncodeAddition()
    {
        var t = CinemaFixture.Transform with { Opacity = new(0, 1), OpacityCurve = 2 };
        var timeline = new CinemaTimeline(CinemaFixture.Document(new Track(CinemaFixture.Image(t), 3)));
        Assert.Equal(new long[] { 255, 128, 1 }, Enumerable.Range(0, 3)
            .Select(i => Assert.Single(timeline.EvaluateFrame(i).Elements).Pose.Blend.NativeAlpha));
        Assert.Equal(new CinemaBlend(600, CinemaBlendMode.Additive, 344), CinemaBlend.FromInterpolatedOpacity(600));
        Assert.Equal(new CinemaBlend(356, CinemaBlendMode.Additive, 100), CinemaBlend.FromInterpolatedOpacity(-100));
        Assert.Equal(2147483648L, CinemaBlend.FromInterpolatedOpacity(int.MinValue).Strength);
        Assert.Equal(CinemaBlendMode.Alpha, CinemaBlend.FromInterpolatedOpacity(255).Mode);
        Assert.Equal(0, CinemaBlend.FromInterpolatedOpacity(256).Strength);
    }

    [Fact]
    public void TheByteFormerlyCalledOpacityCurveControlsRotationOnly()
    {
        var t = CinemaFixture.Transform with { Rotation = new(0, 100), Opacity = new(1, 101), OpacityCurve = 2 };
        var pose = Assert.Single(new CinemaTimeline(CinemaFixture.Document(new Track(CinemaFixture.Image(t), 5))).EvaluateFrame(2).Elements).Pose;
        Assert.Equal(Math.Sin(Math.PI / 5) * 100, pose.RotationDegrees, 10);
        Assert.Equal(51, pose.Blend.NativeAlpha);
    }

    [Fact]
    public void RepeatStartAndNativeLargeStepClockAreExplicitAndFinalFrameIsHeld()
    {
        var timeline = new CinemaTimeline(CinemaFixture.Document(112, false, 2, default, false, new Track(CinemaFixture.Image(), 6)));
        Assert.Equal(5, timeline.EvaluateFrame(900).Frame); Assert.True(timeline.EvaluateFrame(900).IsComplete);
        Assert.Equal(2, timeline.EvaluateFrame(6, true).Frame); Assert.Equal(2, timeline.EvaluateFrame(10, true).Frame);
        Assert.Equal(2, timeline.EvaluateFrame(10, true).Cycle); Assert.False(timeline.EvaluateFrame(10, true).IsComplete);
        var clock = new CinemaPlayback { Repeat = true };
        Assert.Equal(4, clock.Advance(TimeSpan.FromSeconds(8.0 / 60), timeline));
        clock.Paused = true;
        Assert.Equal(4, clock.Advance(TimeSpan.FromSeconds(1), timeline));
        clock.Paused = false; clock.Repeat = false;
        Assert.Equal(5, clock.Advance(TimeSpan.FromSeconds(1), timeline)); Assert.True(clock.IsComplete);
        clock.Seek(TimeSpan.Zero); Assert.False(clock.IsComplete);
        Assert.Equal(0, CinemaPlayback.ToFrame(TimeSpan.FromMilliseconds(8)));
        Assert.Equal(1, CinemaPlayback.ToFrame(TimeSpan.FromMilliseconds(9)));
    }

    [Fact]
    public void ImagePeriodComesFromResourceFrameDelaysAndDoesNotRepeatPropertyEnvelopes()
    {
        var info = new CinemaImageInfo([new(10, 10, 33), new(10, 10, 17)]);
        var transform = CinemaFixture.Transform with { Position = new(default, new(60, 0)) };
        var timeline = new CinemaTimeline(CinemaFixture.Document(new Track(CinemaFixture.Image(transform), 7, Period: 999)), _ => info);
        Assert.Equal(new[] { 0, 0, 1, 0, 0, 1, 0 }, Enumerable.Range(0, 7)
            .Select(i => Assert.IsType<CinemaImageState>(Assert.Single(timeline.EvaluateFrame(i).Elements).Content).FrameIndex));
        Assert.Equal(30, Assert.Single(timeline.EvaluateFrame(3).Elements).Pose.Position.X);
        var inferred = new CinemaTimeline(CinemaFixture.Document(new Track(CinemaFixture.Image(), 0)), _ => info);
        Assert.Equal(3, inferred.DurationFrames);
    }

    [Fact]
    public void OldTimeUnitsDoubleAndMotionReplacesHostPropertiesWithAnchorTranslation()
    {
        var transform = CinemaFixture.Transform with { Position = new(new(10, 20), new(10, 20)) };
        var timeline = new CinemaTimeline(CinemaFixture.Document(106, true, 1, new(3, 4), true, new Track(CinemaFixture.Image(transform), 3)));
        Assert.Equal(6, timeline.DurationFrames); Assert.Equal(2, timeline.RepeatStartFrame);
        var state = new MotionSource(timeline).EvaluateFrame(100, new(100, 200), new(1, 2));
        Assert.True(state.IsComplete); Assert.NotNull(state.Element);
        Assert.Equal(new CinemaPoint(108, 218), state.Element.Pose.Position);
        Assert.True(state.OwnedProperties.HasFlag(MotionOwnedProperties.Opacity));
        var unanchored = new MotionSource(new CinemaTimeline(CinemaFixture.Document(new Track(CinemaFixture.Image(transform)))));
        Assert.Equal(new CinemaPoint(11, 22), unanchored.EvaluateFrame(1, new(100, 200), new(1, 2)).Element!.Pose.Position);
    }

    [Fact]
    public void MotionGapsHoldTheLastAppliedTrackAndFileOrderWinsOverPriority()
    {
        var timeline = new CinemaTimeline(CinemaFixture.Document(new(CinemaFixture.Image(source: "a"), 2, Priority: 99),
            new(CinemaFixture.Image(source: "b"), 2, Start: 4, Priority: -99)));
        var motion = new MotionSource(timeline);
        Assert.Empty(timeline.EvaluateFrame(3).Elements);
        Assert.Equal("a", Assert.IsType<CinemaImageState>(motion.EvaluateFrame(3).Element!.Content).Source);
        Assert.Equal("b", Assert.IsType<CinemaImageState>(motion.EvaluateFrame(100).Element!.Content).Source);
        var overlapping = new CinemaTimeline(CinemaFixture.Document(new(CinemaFixture.Image(source: "a"), Priority: 99),
            new(CinemaFixture.Image(source: "b"), Priority: -99)));
        Assert.Equal(new[] { 1, 0 }, overlapping.EvaluateFrame(0).Elements.Select(e => e.TrackIndex));
        Assert.Equal(1, new MotionSource(overlapping).EvaluateFrame(0, hostPriority: 200).Element!.TrackIndex);
        Assert.Equal(200, new MotionSource(overlapping).EvaluateFrame(0, hostPriority: 200).Element!.Priority);
    }

    [Fact]
    public void SoundChainsDoNotRetriggerAtEveryEnvelopeAndIntervalsIncludeSkippedCues()
    {
        var first = new CinemaSound("cue.ogg", new(1000, 500), new(0, 100), 0, 0);
        var next = first with { Volume = new(1, 0), Pan = new(1, -100) };
        var timeline = new CinemaTimeline(CinemaFixture.Document(new(first, 3), new(next, 3, 0), new(CinemaFixture.Image(), 10)));
        Assert.Equal(500, Assert.Single(timeline.EvaluateFrame(3).Sounds).Volume);
        Assert.Equal(3, Assert.Single(timeline.EvaluateFrame(3).Sounds).PositionFrames);
        var events = timeline.GetSoundEvents(-1, 25, true).ToArray();
        Assert.Equal(new long[] { 0, 6, 10, 16, 20 }, events.Select(e => e.AtFrame));
        Assert.Equal(new[] { CinemaSoundEventKind.Start, CinemaSoundEventKind.Stop, CinemaSoundEventKind.Start,
            CinemaSoundEventKind.Stop, CinemaSoundEventKind.Start }, events.Select(e => e.Kind));
        Assert.Equal(events, timeline.GetSoundEvents(-1, 3, true).Concat(timeline.GetSoundEvents(3, 25, true)));
        Assert.Empty(timeline.GetSoundEvents(3, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => timeline.GetSoundEvents(5, 4).ToArray());
    }

    [Fact]
    public void SoundStopsBeforeTheHeldFinalFrameAndLoopsResumeFromRepeatPoint()
    {
        var sound = new CinemaSound("long.ogg", new(1000, 1000), new(0, 0), 0, 0);
        var timeline = new CinemaTimeline(CinemaFixture.Document(112, false, 2, default, false, new Track(sound, 6)));
        Assert.Empty(timeline.EvaluateFrame(5).Sounds);
        var events = timeline.GetSoundEvents(-1, 10, true).ToArray();
        Assert.Equal(new long[] { 0, 5, 6, 9, 10 }, events.Select(e => e.AtFrame));
        Assert.Equal(2, events[2].Sound.PositionFrames);
    }

    [Fact]
    public void BoxColorsBordersClippingAndSurfaceSelectionAreEvaluated()
    {
        var timeline = new CinemaTimeline(CinemaFixture.Document(new(CinemaFixture.Box(), 5),
            new(new CinemaWipe(1, "", 0, 0, 0, 0), 3, Start: 2),
            new(CinemaFixture.Image(), 3, Start: 5, Flag2: 1)));
        var box = Assert.IsType<CinemaBoxState>(Assert.Single(timeline.EvaluateFrame(2).Elements).Content);
        Assert.Equal(0x7F0080, box.Color); Assert.Equal(12, box.Width); Assert.Equal(1, box.BorderWidth);
        Assert.Equal(0.5, Assert.Single(timeline.EvaluateFrame(3).Wipes).Progress);
        Assert.Equal(0, Assert.Single(timeline.EvaluateFrame(5).Elements).Surface);
        var transform = CinemaFixture.Transform with { ClipOrigin = new(new(2, 3), new(4, 5)),
            ClipSize = new(new(6, 7), new(8, 9)), ScaleX = new(-1, -1) };
        var pose = Assert.Single(new CinemaTimeline(CinemaFixture.Document(new Track(CinemaFixture.Image(transform), Flag0: 1))).EvaluateFrame(0).Elements).Pose;
        Assert.Equal(new CinemaRectangle(2, 3, 6, 7), pose.Clip); Assert.True(pose.FlipX); Assert.Equal(-1, pose.ScaleX);
    }

    [Fact]
    public void EmptyAndProceduralContentAreTotalAndTextStyleIsPreserved()
    {
        Assert.Empty(new CinemaTimeline(CinemaFixture.Document()).EvaluateFrame(0).Elements);
        var particle = new CinemaEffect(CinemaTrackKind.Particle, "", []);
        var text = new CinemaText("hello", 2, "Noto", 24, 7, 3, 0x123456, 1, CinemaFixture.Transform);
        var snapshot = new CinemaTimeline(CinemaFixture.Document(new(particle), new(text))).EvaluateFrame(1);
        Assert.Empty(Assert.IsType<CinemaProceduralState>(snapshot.Elements[0].Content).UnimplementedReason);
        Assert.Equal(text, Assert.IsType<CinemaTextState>(snapshot.Elements[1].Content).Style);
    }

    [Fact]
    public void TileChannelsAndFireParametersSurviveEvaluation()
    {
        var snapshot = new CinemaTimeline(CinemaFixture.Document(new(CinemaFixture.Tile(), 5), new(CinemaFixture.Fire(), 5))).EvaluateFrame(2);
        var tile = Assert.IsType<CinemaImageState>(snapshot.Elements[0].Content).Tile!;
        Assert.Equal(20, tile.Width); Assert.Equal(20, tile.Height);
        Assert.Equal(new CinemaPoint(41, 59), tile.Scroll); Assert.Equal(new CinemaPoint(3, 4), tile.Spacing);
        Assert.Equal(new CinemaRectangle(0, 0, 10, 11), snapshot.Elements[0].Pose.Clip);
        var fire = Assert.IsType<CinemaProceduralState>(snapshot.Elements[1].Content);
        Assert.Equal(new CinemaPoint(12, 12), fire.Size); Assert.Equal(CinemaTrackKind.Fire, fire.Parameters.Kind);
        Assert.Equal(2, fire.LocalFrame); Assert.Empty(fire.UnimplementedReason); Assert.Equal(7, fire.Power);
    }

    [Fact]
    public void BlurChannelsAreInheritedAndInterpolatedWithoutChangingPosition()
    {
        var a = CinemaFixture.Transform with { ExtraPosition = new(new(10, 20), new(30, 40)) };
        var b = a with { ExtraPosition = new(new(-999, -999), new(50, 60)) };
        var timeline = new CinemaTimeline(CinemaFixture.Document(new(CinemaFixture.Image(a), 3), new(CinemaFixture.Image(b), 3, 0)));
        var pose = Assert.Single(timeline.EvaluateFrame(4).Elements).Pose;
        Assert.Equal(40, pose.BlurSpan); Assert.Equal(50, pose.BlurDelay); Assert.Equal(default, pose.Position);
    }

    [Fact]
    public void MotionHoldsThePreviousCycleDuringAnEmptyLoopPrefix()
    {
        var timeline = new CinemaTimeline(CinemaFixture.Document(112, true, 3, default, false,
            new(CinemaFixture.Image(source: "intro"), 2), new(CinemaFixture.Image(source: "tail"), 3, Start: 5)));
        var motion = new MotionSource(timeline);
        Assert.Equal("intro", Assert.IsType<CinemaImageState>(motion.EvaluateFrame(3).Element!.Content).Source);
        var repeated = motion.EvaluateFrame(8, repeat: true).Element!;
        Assert.Equal("tail", Assert.IsType<CinemaImageState>(repeated.Content).Source);
        Assert.Equal(2, repeated.LocalFrame);
    }
}
