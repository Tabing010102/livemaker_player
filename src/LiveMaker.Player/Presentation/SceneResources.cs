using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Text;

namespace LiveMaker.Player.Presentation;

/// <summary>Pins resources without loading them or querying evaluated VM properties.</summary>
public static class SceneResources
{
    // The VM and nested presentation/layout snapshots can release pins without any cache mutation.
    // Recheck those within eight frames under pressure; keep the normal 60-frame pin census for stats.
    internal const int PinnedRecheckFrames = 8;
    internal static bool TrimIfNeeded(int frame, SceneGraph graph, GameMediaCache media, PresentationRenderer renderer, MixerAudioHost? audio = null)
    {
        bool recheckPins = frame % PinnedRecheckFrames == 0;
        if (frame % 60 == 0) { audio?.TrimIdle(); renderer.TrimIdleAtlases(); }
        else if (!media.NeedsTrim(recheckPins) && !renderer.TexturesNeedTrim(recheckPins)) return false;
        Trim(graph, media, renderer);
        return true;
    }
    internal static void Trim(SceneGraph graph, GameMediaCache media, PresentationRenderer renderer)
    {
        var sources = Sources(graph);
        var retained = new HashSet<RgbaImage>(media.ReferencedImages(sources), ReferenceEqualityComparer.Instance);
        renderer.TrimTextures(retained); // Adds retained layout, surface, and transition dependencies for both caches.
        media.Trim(sources, retained);
    }

    private static readonly HashSet<PropertyType> SourceProperties = Enum.GetValues<PropertyType>()
        .Where(p => p.ToString().Contains("SOURCE", StringComparison.Ordinal)).ToHashSet();
    public static HashSet<string> Sources(SceneGraph graph)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? source) { if (!string.IsNullOrEmpty(source) && source != "\0" && !source.StartsWith('$')) sources.Add(GamePath.ParseReference(source).Path); }
        void Cinema(SceneCinema? cinema)
        {
            if (cinema is null) return;
            foreach (var track in cinema.Timeline.Document.Tracks)
            {
                string? source = track.Content switch { CinemaImage image => image.Source, CinemaWipe wipe => wipe.Source, CinemaEffect effect => effect.Source, _ => null };
                if (!string.IsNullOrEmpty(source)) Add(cinema.ResolveResource(source));
            }
        }
        foreach (var obj in graph.Objects)
        {
            foreach (var (property, value) in obj.Properties) if (SourceProperties.Contains(property)) Add(value.AsString());
            Cinema(obj.Cinema); Cinema(obj.Control.Animation.Cinema); Add(obj.Control.Animation.Source);
            if (obj.PreviewSelection is { } selection)
            { Add(selection.Image?.Source); Cinema(selection.Image?.Cinema); Add(selection.Overlay?.Source); Cinema(selection.Overlay?.Cinema); }
            if (obj.PreviewMenu is { } menu)
            {
                string parent = obj.Get(PropertyType.PR_SOURCE).AsString();
                foreach (var button in menu.Buttons)
                    foreach (var (field, value) in button.Fields)
                        if (field.EndsWith("Path", StringComparison.Ordinal) && value.Length > 0) Add(ControlVisual.Relative(parent, value));
            }
            foreach (var item in obj.MenuItems) { Add(item.Animation.Source); Cinema(item.Animation.Cinema); }
            if (obj.TextPlayback is { } playback)
                foreach (var image in playback.Text.Glyphs.OfType<ImageGlyph>()) { Add(image.Source.Text); Add(image.HoverSource?.Text); Add(image.DownSource?.Text); }
        }
        return sources;
    }
    public static void Images(PresentationList scene, ISet<RgbaImage> images)
    {
        foreach (var item in scene.Items)
            switch (item)
            {
                case SpriteItem sprite: images.Add(sprite.Image); break;
                case TileRunItem run: images.Add(run.Image); break;
                case ParticleBatchItem particles: foreach (var p in particles.Sprites) images.Add(p.Image); break;
                case WaveItem wave: Images(wave.Children, images); break;
                case TextItem text:
                    foreach (var inline in text.Layout.Elements.Select(e => e.Fragment).OfType<InlineImage>())
                    { images.Add(inline.Image); if (inline.HoverImage is { } hover) images.Add(hover); if (inline.DownImage is { } down) images.Add(down); }
                    break;
                case CinemaTransitionItem cinema:
                    Images(cinema.From, images); Images(cinema.To, images); if (cinema.Mask is { } mask) images.Add(mask); break;
            }
    }
}
