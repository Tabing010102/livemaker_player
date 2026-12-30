using LiveMaker.Media.Audio;

namespace LiveMaker.Player.Diagnostics;

/// <summary>One per player, across session replacements. Only SubmitLiveVolume runs off the game thread.</summary>
internal sealed class MasterAudioController
{
    private const int DebounceMs = 300;
    private const int CommitFlag = 1 << 7; // Volume occupies the low seven bits, including zero.
    private const int Empty = -1;
    private int submitted = Empty;
    private readonly PerformanceSettings settings;
    private AudioMixer? mixer;
    private long? dueMs;
    private (int Volume, bool Muted) saved;

    internal MasterAudioController(PerformanceSettings settings)
    {
        this.settings = settings;
        saved = (Volume, Muted);
        // Saving a different preference also writes the current preview to the same file.
        settings.GlobalSaved += () => { saved = (Volume, Muted); dueMs = null; };
    }

    internal int Volume => settings.MasterVolume.Value;
    internal bool Muted => settings.Muted.Value;
    internal long Version { get; private set; }

    internal void Rebind(AudioMixer next)
    {
        mixer = next;
        next.SetMasterAudio(Volume, Muted);
    }

    internal void ToggleMute() => SetMuted(!Muted);

    internal void SetMuted(bool muted)
    {
        Interlocked.Exchange(ref submitted, Empty);
        Apply(Volume, muted);
        Commit();
    }

    internal void SetVolume(int volume)
    {
        Interlocked.Exchange(ref submitted, Empty);
        ApplyVolume(volume);
        Commit();
    }

    // PerformanceSettings.Reset persists all fields together, once.
    internal void Reset()
    {
        Interlocked.Exchange(ref submitted, Empty);
        dueMs = null;
        var before = (Volume, Muted);
        settings.MasterVolume.Reset(); settings.Muted.Reset();
        if (before != (Volume, Muted)) Publish();
    }

    /// <summary>Latest value and release flag travel together, independent of the debug command queue.</summary>
    internal void SubmitLiveVolume(int volume, bool commitNow = false) =>
        Interlocked.Exchange(ref submitted, Math.Clamp(volume, 0, 100) | (commitNow ? CommitFlag : 0));

    /// <summary>Consume one preview per frame. Forced saves also drain the final, unobserved submission.</summary>
    internal void FlushPendingSave(long wallMs, bool force = false)
    {
        int intent = Interlocked.Exchange(ref submitted, Empty);
        if (intent != Empty)
        {
            if (ApplyVolume(intent & ~CommitFlag)) dueMs = wallMs + DebounceMs;
            force |= (intent & CommitFlag) != 0;
        }
        if (force || wallMs >= dueMs) Commit();
    }

    private bool ApplyVolume(int volume) => Apply(Math.Clamp(volume, 0, 100), volume <= 0 && Muted);

    private bool Apply(int volume, bool muted)
    {
        if ((Volume, Muted) == (volume, muted)) return false;
        if (Volume != volume) settings.MasterVolume.Set(volume);
        if (Muted != muted) settings.Muted.Set(muted);
        Publish();
        return true;
    }

    private void Publish()
    {
        mixer?.SetMasterAudio(Volume, Muted);
        Version++;
    }

    private void Commit()
    {
        dueMs = null;
        if (saved != (Volume, Muted)) settings.SaveGlobal();
    }
}
