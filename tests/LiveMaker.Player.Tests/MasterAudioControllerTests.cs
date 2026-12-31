using LiveMaker.Media.Audio;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class MasterAudioControllerTests
{
    [Fact]
    public async Task ProducerBurstIsOnePreviewAndTheLastChangeRestartsTheWallClockDeadline()
    {
        string root = PerformanceSettingsTests.Scratch();
        var settings = PerformanceSettingsTests.Load(root);
        int writes = 0; settings.GlobalSaved += () => writes++;
        using var mixer = new AudioMixer(); var control = settings.MasterAudio; control.Rebind(mixer);
        await Task.Run(() =>
        {
            for (int i = 0; i < 1000; i++) control.SubmitLiveVolume(i % 100);
        }, TestContext.Current.CancellationToken);
        Assert.Equal((100, 100, 0L), (mixer.MasterVolume, settings.MasterVolume.Value, control.Version));
        control.FlushPendingSave(1000);
        Assert.Equal((99, 99, 1L), (mixer.MasterVolume, settings.MasterVolume.Value, control.Version));
        control.SubmitLiveVolume(42); control.FlushPendingSave(1299);
        Assert.Equal((42, 42, 2L), (mixer.MasterVolume, settings.MasterVolume.Value, control.Version));
        control.FlushPendingSave(1300); control.FlushPendingSave(1598);
        Assert.Equal(0, writes); Assert.False(File.Exists(settings.GlobalPath));
        control.FlushPendingSave(1599); control.FlushPendingSave(1900, force: true);
        Assert.Equal(1, writes); Assert.Equal(42, PerformanceSettingsTests.Load(root).MasterVolume.Value);
        for (int i = 0; i < 1000; i++)
        {
            control.SubmitLiveVolume(42, commitNow: i % 2 == 0); control.FlushPendingSave(2000 + i);
        }
        control.SetVolume(42); control.SetMuted(false); control.FlushPendingSave(4000, force: true);
        Assert.Equal(1, writes); Assert.Equal(2, control.Version);
    }

    [Fact]
    public void ReleaseAndForcedShutdownEachPersistExactlyOnceEvenWithoutAnotherFrame()
    {
        string root = PerformanceSettingsTests.Scratch(); var settings = PerformanceSettingsTests.Load(root);
        var control = settings.MasterAudio; int writes = 0; settings.GlobalSaved += () => writes++;
        using var mixer = new AudioMixer(); control.Rebind(mixer);
        control.SubmitLiveVolume(60); control.FlushPendingSave(0);
        control.SubmitLiveVolume(60, commitNow: true); control.FlushPendingSave(10);
        // A trackbar can report both THUMBPOSITION and ENDTRACK for the same release.
        control.SubmitLiveVolume(60, commitNow: true); control.FlushPendingSave(11);
        Assert.Equal(1, writes); Assert.Equal(1, control.Version);
        Assert.Equal(60, PerformanceSettingsTests.Load(root).MasterVolume.Value);
        control.SubmitLiveVolume(5); control.FlushPendingSave(20);
        control.SubmitLiveVolume(70); control.SubmitLiveVolume(25);
        control.FlushPendingSave(21, force: true); control.FlushPendingSave(1000); control.FlushPendingSave(1001, force: true);
        Assert.Equal(2, writes); Assert.Equal(25, mixer.MasterVolume); Assert.Equal(25, PerformanceSettingsTests.Load(root).MasterVolume.Value);
        control.SubmitLiveVolume(0); control.FlushPendingSave(1002); Assert.False(mixer.Muted);
        control.SubmitLiveVolume(25); control.FlushPendingSave(1003); control.FlushPendingSave(1303);
        Assert.Equal(2, writes); // A drag back to the saved value needs no replacement.
    }

    [Fact]
    public void DiscreteCommandsDiscardOlderUnconsumedPreviews()
    {
        string root = PerformanceSettingsTests.Scratch(); var settings = PerformanceSettingsTests.Load(root);
        using var mixer = new AudioMixer(); var control = settings.MasterAudio; control.Rebind(mixer);
        int writes = 0; settings.GlobalSaved += () => writes++;

        control.SubmitLiveVolume(25); control.SetMuted(true); control.FlushPendingSave(0);
        Assert.Equal((100, true, 1L), (mixer.MasterVolume, mixer.Muted, control.Version));
        control.SubmitLiveVolume(15, commitNow: true); control.SetVolume(60); control.FlushPendingSave(16);
        Assert.Equal((60, false, 2L), (mixer.MasterVolume, mixer.Muted, control.Version));
        control.SubmitLiveVolume(30); control.SetVolume(60); control.FlushPendingSave(400, force: true);
        Assert.Equal(2, writes); Assert.Equal(60, PerformanceSettingsTests.Load(root).MasterVolume.Value);
    }

    [Fact]
    public void RebindingRetainsPreviewsAndMuteAndOnlyControlsTheNewSession()
    {
        string root = PerformanceSettingsTests.Scratch(); var settings = PerformanceSettingsTests.Load(root);
        using var first = new AudioMixer(); using var second = new AudioMixer(); using var third = new AudioMixer();
        var control = settings.MasterAudio; control.Rebind(first);
        int writes = 0; settings.GlobalSaved += () => writes++;
        control.SubmitLiveVolume(32); control.FlushPendingSave(0); control.Rebind(second);
        Assert.Equal((32, false), (second.MasterVolume, second.Muted)); Assert.Equal(0, writes);
        control.FlushPendingSave(300); Assert.Equal(1, writes);
        control.SubmitLiveVolume(40); control.FlushPendingSave(310); control.ToggleMute();
        Assert.Equal(2, writes); Assert.Equal((32, false), (first.MasterVolume, first.Muted));
        control.FlushPendingSave(320, force: true); control.Rebind(third);
        Assert.Equal((40, true), (third.MasterVolume, third.Muted)); Assert.Equal(3, control.Version);
        var saved = PerformanceSettingsTests.Load(root); Assert.Equal((40, true), (saved.MasterVolume.Value, saved.Muted.Value));
        control.SubmitLiveVolume(0); control.FlushPendingSave(330); Assert.True(third.Muted);
        control.SubmitLiveVolume(55, commitNow: true); control.FlushPendingSave(340);
        Assert.Equal((55, false), (third.MasterVolume, third.Muted)); Assert.Equal((40, true), (second.MasterVolume, second.Muted));
        control.FlushPendingSave(999); Assert.Equal(3, writes); Assert.Equal(5, control.Version);
    }

    [Fact]
    public void OtherGlobalEditsAndDiscreteVolumeCommitThePreviewWithoutASecondWrite()
    {
        string root = PerformanceSettingsTests.Scratch(); var settings = PerformanceSettingsTests.Load(root);
        var control = settings.MasterAudio; int writes = 0; settings.GlobalSaved += () => writes++;
        control.SubmitLiveVolume(75); control.FlushPendingSave(0);
        settings.FrameCap.Set(30); settings.SaveGlobal(); control.FlushPendingSave(300);
        Assert.Equal(1, writes); Assert.Equal(75, PerformanceSettingsTests.Load(root).MasterVolume.Value);
        control.SubmitLiveVolume(70); control.FlushPendingSave(310); control.SetVolume(50);
        Assert.Equal(2, writes); Assert.Equal(50, PerformanceSettingsTests.Load(root).MasterVolume.Value);
        control.FlushPendingSave(1000, force: true); Assert.Equal(2, writes);
    }
}
