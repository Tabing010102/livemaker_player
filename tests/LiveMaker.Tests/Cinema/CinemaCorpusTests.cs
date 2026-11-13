using System.Text.Json;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;
using LiveMaker.Core.Imaging;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Cinema;

public sealed class CinemaCorpusTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false, 12, 2)]
    [InlineData(true, 15, 6)]
    public void EveryRealTimelineEvaluatesEveryFrameIncludingCompletionAndRepeat(bool official, int expectedCinema, int expectedMotion)
    {
        string directory = official ? TestResources.OfficialDirectory : TestResources.SampleExtractDirectory;
        var report = new List<object>(); int cinema = 0, motion = 0; long frames = 0, elementCount = 0;
        foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(p => Path.GetExtension(p).Equals(".lcm", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(p).Equals(".lmt", StringComparison.OrdinalIgnoreCase)))
        {
            var document = Read(path);
            if (document.Signature == "LiveMotion") motion++; else cinema++;
            var resources = new Resources(path, directory);
            var timeline = new CinemaTimeline(document, resources.Info);
            var source = new MotionSource(timeline);
            for (long frame = 0; frame <= timeline.DurationFrames; frame++)
            {
                var snapshot = timeline.EvaluateFrame(frame); frames++;
                elementCount += snapshot.Elements.Count;
                foreach (var element in snapshot.Elements)
                {
                    Assert.True(double.IsFinite(element.Pose.RotationDegrees));
                    Assert.True(double.IsFinite(element.Pose.ScaleX)); Assert.True(double.IsFinite(element.Pose.ScaleY));
                }
                if (document.Signature == "LiveMotion") source.EvaluateFrame(frame);
            }
            Assert.True(timeline.EvaluateFrame(timeline.DurationFrames).IsComplete);
            Assert.False(timeline.EvaluateFrame(timeline.DurationFrames + 1, true).IsComplete);
            var events = timeline.GetSoundEvents(-1, timeline.DurationFrames * 2 + 1, true).ToArray();
            Assert.Equal(events.OrderBy(e => e.AtFrame), events);
            Assert.Empty(resources.Missing);
            report.Add(new { File = Path.GetRelativePath(directory, path), document.Version,
                Duration = timeline.DurationFrames, Tracks = document.Tracks.Count, SoundEvents = events.Length,
                Extensions = document.Tracks.Count(t => t.Content is CinemaImage image && image.Transform.ExtraPosition != default),
                Parameters = document.Tracks.Select(t => t.Parameter).Distinct().ToArray(),
                FirstFrame = timeline.EvaluateFrame(0).Elements.Count });
        }
        Assert.Equal(expectedCinema, cinema); Assert.Equal(expectedMotion, motion);
        string reportPath = Path.Combine(EvidenceDirectory, official ? "official-evaluation.json" : "sample-evaluation.json");
        File.WriteAllText(reportPath, JsonSerializer.Serialize(new { cinema, motion, frames, elementCount, files = report }, new JsonSerializerOptions { WriteIndented = true }));
        output.WriteLine($"LCM={cinema}, LMT={motion}; evaluated frames={frames}, elements={elementCount}; {reportPath}");
    }

    [Fact]
    public void WhiteFlashPixelsFollowNativeDefaultOpacityAndInheritedEndpoints()
    {
        string directory = TestResources.SampleExtractDirectory;
        string[] files = Directory.GetFiles(directory, "*.lmt", SearchOption.AllDirectories);
        Assert.Equal(2, files.Length);
        foreach (string path in files)
        {
            var document = Read(path); var resources = new Resources(path, directory);
            var timeline = new CinemaTimeline(document, resources.Info);
            long[] expected = timeline.DurationFrames == 6 ? [1, 128, 255, 255, 255, 1]
                : [1, 85, 170, 255, 255, 255, 255, 255, 255, 255, 128, 1];
            Assert.Equal(expected.Length, timeline.DurationFrames);
            for (int i = 0; i < expected.Length; i++)
            {
                var snapshot = timeline.EvaluateFrame(i);
                Assert.Equal(expected[i], Assert.Single(snapshot.Elements).Pose.Blend.NativeAlpha);
                var image = CpuCinemaCompositor.Render(document.Width, document.Height, snapshot.Elements, resources.Pixels);
                int offset = ((document.Height / 2) * document.Width + document.Width / 2) * 4;
                Assert.Equal(expected[i], image.Pixels[offset]);
                if (i == 0 || expected[i] == 128 || i == expected.Length - 1 || i == document.Tracks[0].Duration)
                    Save(image, $"flash-{expected.Length}-frame-{i}.png");
            }
        }
    }

    [Fact]
    public void OfficialDecisionMotionStartsWithUnclampedAdditiveStrengthAndEndsOpaque()
    {
        string directory = TestResources.OfficialDirectory;
        string path = Directory.GetFiles(directory, "*.lmt", SearchOption.AllDirectories).Order(StringComparer.Ordinal).First();
        var document = Read(path); var resources = new Resources(path, directory);
        var timeline = new CinemaTimeline(document, resources.Info);
        Assert.Equal(344, Assert.Single(timeline.EvaluateFrame(0).Elements).Pose.Blend.Strength);
        Assert.Equal(CinemaBlendMode.Additive, Assert.Single(timeline.EvaluateFrame(0).Elements).Pose.Blend.Mode);
        Assert.Equal(CinemaBlendMode.Alpha, Assert.Single(timeline.EvaluateFrame(11).Elements).Pose.Blend.Mode);
        foreach (long frame in new long[] { 0, 6, 11 })
            Save(CpuCinemaCompositor.Render(document.Width, document.Height, timeline.EvaluateFrame(frame).Elements, resources.Pixels, 32), $"decision-frame-{frame}.png");
    }

    [Fact]
    public void CpuEvidenceChecksBoxColorEndpointsAndClipBoundaries()
    {
        var timeline = new CinemaTimeline(CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Box(), 5)));
        foreach (int frame in new[] { 0, 2, 4 })
        {
            var image = CpuCinemaCompositor.Render(32, 24, timeline.EvaluateFrame(frame).Elements, _ => null);
            int offset = (8 * 32 + 8) * 4;
            Assert.Equal(frame == 0 ? 255 : frame == 2 ? 128 : 0, image.Pixels[offset]);
            Assert.Equal(frame == 0 ? 0 : frame == 2 ? 127 : 255, image.Pixels[offset + 2]);
            Assert.Equal(0, image.Pixels[(3 * 32 + 2) * 4]);
            Save(image, $"synthetic-box-frame-{frame}.png");
        }
    }

    private static CinemaDocument Read(string path) => Path.GetExtension(path).Equals(".lmt", StringComparison.OrdinalIgnoreCase)
        ? LmtReader.Read(File.ReadAllBytes(path)) : LcmReader.Read(File.ReadAllBytes(path));

    private static string EvidenceDirectory
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LiveMakerPlayer.slnx"))) directory = directory.Parent;
            Assert.NotNull(directory);
            string path = Path.Combine(directory.FullName, "tmp", "cinema"); Directory.CreateDirectory(path); return path;
        }
    }

    private static void Save(RgbaImage image, string name)
    {
        using var file = File.Create(Path.Combine(EvidenceDirectory, name)); StandardImageCodec.WritePng(image, file);
    }

    private sealed class Resources(string container, string root)
    {
        private readonly Dictionary<string, GalDocument?> images = new(StringComparer.Ordinal);
        internal HashSet<string> Missing { get; } = [];
        private GalDocument? Load(string source)
        {
            if (images.TryGetValue(source, out var image)) return image;
            string relative = source.Replace('\\', Path.DirectorySeparatorChar);
            string path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(container)!, relative));
            if (!File.Exists(path)) path = Path.GetFullPath(Path.Combine(root, relative));
            if (!File.Exists(path)) { Missing.Add(source); images[source] = null; return null; }
            return images[source] = GalDecoder.Decode(File.ReadAllBytes(path));
        }
        internal CinemaImageInfo? Info(string source) => Load(source) is { } image
            ? new(image.Frames.Select(f => new CinemaImageFrameInfo(f.Width, f.Height, f.DelayMilliseconds)).ToArray()) : null;
        internal RgbaImage? Pixels(CinemaImageState state) => Load(state.Source)?.Frames[state.FrameIndex].Composite;
    }
}
