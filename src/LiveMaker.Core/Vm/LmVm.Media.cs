using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Host;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    public IVideoHost Video { get; }
    private IAudioHost MediaHost(SceneObject item) => item.Kind == SceneObjectKind.Movie ? Video : Audio;
    private IAudioHost MediaHost(string name) => Scene.Find(name) is { } item ? MediaHost(item) : Audio;
    private void LoadMovie(SceneObject item, string source, byte[] bytes)
    {
        Video.Load(item.Name, source, bytes, Now);
        var size = Video.GetSize(item.Name);
        item.Set(PropertyType.PR_ORIGWIDTH, size.Width); item.Set(PropertyType.PR_ORIGHEIGHT, size.Height);
        item.Set(PropertyType.PR_WIDTH, size.Width); item.Set(PropertyType.PR_HEIGHT, size.Height);
    }
    private void RestoreNativeMovie(SceneObject item, SaveRecord record)
    {
        if (item.Kind != SceneObjectKind.Movie) return;
        if (record.Get<bool>("PlayState")) Video.Play(item.Name, item.Get(PropertyType.PR_REPEAT).AsBool(), Now);
        Video.Seek(item.Name, item.Get(PropertyType.PR_INDEX).AsInt(), Now);
        item.MediaWasPlaying = Video.GetPlayback(item.Name).Playing;
    }
}
