using LiveMaker.Core.Cinema;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lcm;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private LmValue GetCinemaClipProperty(string component, string name, int property)
    {
        var clip = Scene.Find(component)?.Cinema?.Timeline.Document.Tracks.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return clip is null || name.Length == 0 ? LmValue.Zero : CinemaClipProperties.Access(clip, (CinemaProperty)property);
    }

    private void SetCinemaClipProperty(string component, string name, int property, LmValue value)
    {
        if (Scene.Find(component) is not { Cinema: { } cinema } owner || name.Length == 0 || !Enum.IsDefined((CinemaProperty)property)) return;
        var index = cinema.Timeline.Document.Tracks.ToList().FindIndex(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        ApplyCinemaClipProperty(owner, index, (CinemaProperty)property, value);
        EvaluateCinema(owner);
    }

    private void ApplyCinemaClipProperty(SceneObject owner, int index, CinemaProperty property, LmValue value)
    {
        var cinema = owner.Cinema!; var source = cinema.Timeline.Document;
        if ((uint)index >= source.Tracks.Count) return;
        var tracks = source.Tracks.Select(t => t.Clone()).ToArray();
        CinemaClipProperties.Access(tracks[index], property, value);
        var document = new CinemaDocument
        {
            Signature = source.Signature, Version = source.Version, Width = source.Width, Height = source.Height,
            BackgroundColor = source.BackgroundColor, AnchorEnabled = source.AnchorEnabled, Anchor = source.Anchor,
            Parameter = source.Parameter, Tracks = tracks, OriginalBytes = source.OriginalBytes
        };
        cinema.Timeline = new(document, path => CinemaImageMetadata(cinema.ResolveResource(path)));
        if (cinema.Motion is not null) cinema.Motion = new(cinema.Timeline);
        cinema.ClipOverrides[(index, property)] = value;
        if (property == CinemaProperty.COP_SOURCE) StopCinemaSounds(owner);
    }
}
