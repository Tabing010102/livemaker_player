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

    // TLiveSound stores a mode byte (normal/fade-in/stopped/fade-out), not PR_PLAYING.
    // Its writer deliberately stops short, non-looping effects on reload (sample VA 135308).
    private void CaptureNativeSound(SceneObject item, SaveRecord record)
    {
        var audio = Audio.GetPlayback(item.Name);
        int remaining = (int)Math.Clamp(mediaStops.GetValueOrDefault(item.Name) - Now, 0, int.MaxValue);
        byte mode = remaining > 0 ? (byte)3 : (byte)((audio.Playing || audio.Paused) && (item.Get(PropertyType.PR_REPEAT).AsBool() || audio.DurationMs >= 3000) ? 0 : 2);
        record["PlayState"].Value = mode;
        record["Index"].Value = (int)audio.PositionMs;
        record["Native_03C"].Value = remaining;
    }

    private void RestoreNativeSound(SceneObject item, SaveRecord record)
    {
        string name = item.Name;
        if (item.Get(PropertyType.PR_MUTEONLOAD).AsBool()) item.Set(PropertyType.PR_VOLUME, 0);
        Audio.SetVolume(name, item.Get(PropertyType.PR_VOLUME).AsFloat() / 1000, item.Get(PropertyType.PR_BALANCE).AsFloat() / 10000);
        bool repeat = item.Get(PropertyType.PR_REPEAT).AsBool();
        Audio.SetRepeat(name, repeat, item.Get(PropertyType.PR_REPEATPOS).AsInt());
        byte mode = record.Get<byte>("PlayState");
        if (mode is not (0 or 1 or 3)) return;
        int fade = Math.Max(0, record.Get<int>("Native_03C"));
        Audio.Play(name, repeat, Now, mode == 1 ? fade : 0);
        Audio.Seek(name, item.Get(PropertyType.PR_REWINDONLOAD).AsBool() ? 0 : record.Get<int>("Index"), Now);
        Audio.SetPaused(name, item.Get(PropertyType.PR_PAUSED).AsBool() || record.Get<byte>("Native_04C") != 0, Now);
        if (mode == 3) { Audio.FadeOut(name, fade); mediaStops[name] = Now + fade; }
        item.MediaWasPlaying = Audio.GetPlayback(name).Playing;
    }
}
