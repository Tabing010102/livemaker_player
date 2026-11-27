using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LiveMaker.Media.Audio;
using Raylib_cs;

namespace LiveMaker.Player.Audio;

/// <summary>Raylib owns one process-wide audio device. Dispose before unloading the library.</summary>
public sealed unsafe class RaylibAudioOutput : IDisposable
{
    private static AudioMixer? activeMixer;
    private static long callbackFailures;
    private static readonly object Ownership = new();
    private AudioStream stream;
    private bool disposed;
    private bool suspended;
    public static long CallbackFailures => Interlocked.Read(ref callbackFailures);
    internal void UseMixer(AudioMixer mixer) => Volatile.Write(ref activeMixer, mixer);

    public RaylibAudioOutput(AudioMixer mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        lock (Ownership)
        {
            if (activeMixer is not null) throw new InvalidOperationException("Only one Raylib audio output may be active.");
            Raylib.InitAudioDevice();
            try
            {
                if (!Raylib.IsAudioDeviceReady()) throw new InvalidOperationException("Audio device initialization failed.");
                Raylib.SetAudioStreamBufferSizeDefault(1024);
                stream = Raylib.LoadAudioStream((uint)mixer.OutputSampleRate, 32, 2);
                if (!Raylib.IsAudioStreamValid(stream)) throw new InvalidOperationException("Audio stream initialization failed.");
                // raylib 6 MixAudioFrames applies 0.5*x*(3-x*x) to each channel,
                // even for pre-mixed stereo (center x=.5 => 11/16). Our bus is already panned.
                Raylib.SetAudioStreamVolume(stream, 16f / 11);
                Volatile.Write(ref activeMixer, mixer);
                Raylib.SetAudioStreamCallback(stream, &Callback);
                Raylib.PlayAudioStream(stream);
            }
            catch
            {
                if (stream.Buffer != 0) Raylib.UnloadAudioStream(stream);
                Volatile.Write(ref activeMixer, null);
                Raylib.CloseAudioDevice(); throw;
            }
        }
    }

    public void SetSuspended(bool value)
    {
        if (suspended == value) return;
        suspended = value;
        if (value) Raylib.PauseAudioStream(stream); else Raylib.ResumeAudioStream(stream);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Callback(void* data, uint frames)
    {
        var output = new Span<float>(data, checked((int)frames * 2));
        try
        {
            var mixer = Volatile.Read(ref activeMixer);
            if (mixer is null) output.Clear(); else mixer.Render(output);
        }
        catch { output.Clear(); Interlocked.Increment(ref callbackFailures); }
    }

    public void Dispose()
    {
        lock (Ownership)
        {
            if (disposed) return;
            disposed = true;
            Raylib.StopAudioStream(stream);
            Raylib.UnloadAudioStream(stream);
            Raylib.CloseAudioDevice();
            Volatile.Write(ref activeMixer, null);
        }
    }
}
