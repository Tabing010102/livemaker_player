// WASAPI shared-mode loopback, implemented with Windows COM only (no third-party dependency).
// Callers explicitly opt in because loopback contains every application on the default render endpoint.
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public sealed class VerificationLoopback : IDisposable
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class EnumeratorClass { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        int EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    { [PreserveSig] int Activate(ref Guid id, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object service); }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, IntPtr format, ref Guid session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICapture
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong qpc);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
    public sealed class Result
    {
        public string StartedUtc, EndedUtc, Error;
        public int SampleRate, Channels, Bits, Discontinuities, TimestampErrors;
        public long Frames, Packets, InsertedSilentFrames;
        public double Peak, Rms, FirstPacketWallMs;
        public bool SystemWide = true;
        public bool LevelMetricsAvailable;
        public Level[] Seconds;
    }
    public sealed class Level { public double StartSeconds, DurationSeconds, Peak, Rms; public long Frames; }
    private readonly string path;
    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
    private volatile bool stop;
    public Result Summary { get; } = new Result();
    private VerificationLoopback(string path)
    { this.path = path; thread = new Thread(Record) { IsBackground = true, Name = "Verification WASAPI loopback" }; thread.SetApartmentState(ApartmentState.MTA); thread.Start(); }
    public static VerificationLoopback Start(string path)
    {
        var recorder = new VerificationLoopback(path);
        if (!recorder.ready.Wait(5000)) { recorder.Dispose(); throw new IOException("WASAPI loopback initialization timed out."); }
        if (recorder.Summary.Error != null) { recorder.Dispose(); throw new IOException(recorder.Summary.Error); }
        return recorder;
    }
    private static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }
    private void Record()
    {
        IDevices devices = null; IDevice device = null; IAudioClient client = null; ICapture capture = null;
        IntPtr format = IntPtr.Zero; bool started = false; BinaryWriter writer = null;
        long dataStart = 0, factOffset = 0; double sumSquares = 0; long sampleCount = 0;
        var levels = new Dictionary<long, (double Squares, double Peak)>();
        var clock = Stopwatch.StartNew(); Summary.StartedUtc = DateTime.UtcNow.ToString("O");
        try
        {
            devices = (IDevices)new EnumeratorClass(); Check(devices.GetDefaultAudioEndpoint(0, 0, out device));
            Guid clientId = typeof(IAudioClient).GUID; Check(device.Activate(ref clientId, 23, IntPtr.Zero, out object service)); client = (IAudioClient)service;
            Check(client.GetMixFormat(out format)); int length = 18 + (ushort)Marshal.ReadInt16(format, 16);
            if (length > 4096) throw new IOException("Unexpected WASAPI format size.");
            byte[] fmt = new byte[length]; Marshal.Copy(format, fmt, 0, length);
            ushort tag = BitConverter.ToUInt16(fmt, 0); Summary.Channels = BitConverter.ToUInt16(fmt, 2); Summary.SampleRate = BitConverter.ToInt32(fmt, 4);
            int align = BitConverter.ToUInt16(fmt, 12); Summary.Bits = BitConverter.ToUInt16(fmt, 14);
            bool floating = tag == 3 || tag == 0xfffe && length >= 40 && BitConverter.ToInt32(fmt, 24) == 3;
            Summary.LevelMetricsAvailable = floating && Summary.Bits == 32 || !floating && Summary.Bits == 16;
            if (align < 1 || Summary.Bits < 8 || Summary.Bits > 64 || Summary.Bits % 8 != 0 || Summary.SampleRate < 8000 || Summary.SampleRate > 384000) throw new IOException("Unexpected WASAPI sample format.");
            Guid session = Guid.NewGuid(); Check(client.Initialize(0, 0x20000, 10000000, 0, format, ref session));
            Guid captureId = typeof(ICapture).GUID; Check(client.GetService(ref captureId, out object captureService)); capture = (ICapture)captureService;
            writer = new BinaryWriter(File.Create(path), Encoding.ASCII, false);
            writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(0); writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(length); writer.Write(fmt);
            if ((length & 1) != 0) writer.Write((byte)0);
            writer.Write(Encoding.ASCII.GetBytes("fact")); writer.Write(4); factOffset = writer.BaseStream.Position; writer.Write(0);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(0); dataStart = writer.BaseStream.Position;
            double startQpc = Stopwatch.GetTimestamp() * (10000000.0 / Stopwatch.Frequency);
            clock.Restart(); Summary.StartedUtc = DateTime.UtcNow.ToString("O");
            Check(client.Start()); started = true; ready.Set();
            var silence = new byte[Math.Max(align, align * 4096)];
            ulong nextDevicePosition = 0; bool haveDevicePosition = false;
            while (true)
            {
                Check(capture.GetNextPacketSize(out uint packet));
                if (packet == 0) { if (stop) break; Thread.Sleep(10); continue; }
                Check(capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong qpc));
                try
                {
                    if (Summary.Packets == 0) Summary.FirstPacketWallMs = clock.Elapsed.TotalMilliseconds;
                    if ((flags & 1) != 0) Summary.Discontinuities++;
                    if ((flags & 4) != 0) Summary.TimestampErrors++;
                    // QPC aligns the first packet; integer device positions preserve subsequent PCM exactly.
                    // Re-rounding QPC for every packet could insert artificial single-sample gaps.
                    long gap = 0;
                    if ((flags & 4) == 0)
                    {
                        gap = haveDevicePosition && position >= nextDevicePosition ? checked((long)(position - nextDevicePosition))
                            : Math.Max(0, (long)Math.Round((qpc - startQpc) * Summary.SampleRate / 10000000.0) - Summary.Frames);
                    }
                    nextDevicePosition = position + frames; haveDevicePosition = (flags & 4) == 0;
                    gap = Math.Clamp(gap, 0, (long)Summary.SampleRate * 60);
                    Summary.InsertedSilentFrames += gap;
                    while (gap > 0) { int n = (int)Math.Min(gap, silence.Length / align); writer.Write(silence, 0, n * align); Summary.Frames += n; sampleCount += n * Summary.Channels; gap -= n; }
                    var bytes = new byte[checked((int)frames * align)];
                    if ((flags & 2) == 0) Marshal.Copy(data, bytes, 0, bytes.Length);
                    writer.Write(bytes); Summary.Frames += frames; Summary.Packets++;
                    for (int i = 0; i < bytes.Length; i += Summary.Bits / 8)
                    {
                        double value = floating && Summary.Bits == 32 ? BitConverter.ToSingle(bytes, i)
                            : !floating && Summary.Bits == 16 ? BitConverter.ToInt16(bytes, i) / 32768.0 : 0;
                        if (!double.IsFinite(value)) continue;
                        Summary.Peak = Math.Max(Summary.Peak, Math.Abs(value)); sumSquares += value * value; sampleCount++;
                        long second = (Summary.Frames - frames + i / align) / Summary.SampleRate;
                        levels.TryGetValue(second, out var level);
                        levels[second] = (level.Squares + value * value, Math.Max(level.Peak, Math.Abs(value)));
                    }
                    if (writer.BaseStream.Length > 1024L * 1024 * 1024) throw new IOException("Loopback recording reached its 1 GiB limit.");
                }
                finally { Check(capture.ReleaseBuffer(frames)); }
            }
        }
        catch (Exception error) { Summary.Error = error.Message; }
        finally
        {
            if (started) client.Stop();
            if (writer != null && dataStart != 0)
            {
                long size = writer.BaseStream.Length;
                writer.BaseStream.Position = 4; writer.Write(checked((int)(size - 8)));
                writer.BaseStream.Position = factOffset; writer.Write(checked((int)Summary.Frames));
                writer.BaseStream.Position = dataStart - 4; writer.Write(checked((int)(size - dataStart))); writer.Dispose();
            }
            else if (writer != null) writer.Dispose();
            Summary.Rms = sampleCount == 0 ? 0 : Math.Sqrt(sumSquares / sampleCount); Summary.EndedUtc = DateTime.UtcNow.ToString("O");
            var bins = new List<Level>();
            if (Summary.LevelMetricsAvailable && Summary.SampleRate > 0) for (long second = 0; second * Summary.SampleRate < Summary.Frames; second++)
            {
                long frames = Math.Min(Summary.SampleRate, Summary.Frames - second * Summary.SampleRate);
                levels.TryGetValue(second, out var level);
                bins.Add(new Level { StartSeconds = second, DurationSeconds = (double)frames / Summary.SampleRate, Frames = frames,
                    Peak = level.Peak, Rms = Math.Sqrt(level.Squares / (frames * Summary.Channels)) });
            }
            Summary.Seconds = bins.ToArray();
            if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
            foreach (object value in new object[] { capture, client, device, devices }) if (value != null) Marshal.ReleaseComObject(value);
            ready.Set();
        }
    }
    public void Dispose()
    {
        stop = true;
        if (!thread.Join(5000)) Summary.Error = "Loopback worker did not stop within five seconds.";
    }
}
