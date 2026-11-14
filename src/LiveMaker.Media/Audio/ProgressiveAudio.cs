using System.Collections.Concurrent;

namespace LiveMaker.Media.Audio;

/// <summary>A forward-only decoder, owned exclusively by a prefetch worker.</summary>
public interface IPcmDecoder : IDisposable
{
    int Read(float[] samples, int offset, int count);
}

/// <summary>Header-derived timeline and a bounded, independently seekable PCM window per voice.</summary>
public sealed class ProgressiveAudio
{
    public const int BlockFrames = 4096;
    public const int WindowBlocks = 24;
    private readonly Func<IPcmDecoder> open;
    private readonly float[]? prefix;
    private long residentBytes;
    public long PaddedFrames { get; internal set; }
    public long ResidentBytes => Interlocked.Read(ref residentBytes);
    public int SampleRate { get; }
    public int Channels { get; }
    public long FrameCount { get; }

    public ProgressiveAudio(int sampleRate, int channels, long frames, Func<IPcmDecoder> open, bool warmStart = true)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (sampleRate is < 1 or > 384000 || channels is not (1 or 2) || frames < 0) throw new ArgumentOutOfRangeException(nameof(frames));
        SampleRate = sampleRate; Channels = channels; FrameCount = frames; this.open = open;
        if (warmStart && frames > 0)
        {
            using var decoder = open();
            prefix = new float[checked((int)Math.Min(frames, BlockFrames) * channels)];
            ReadBlock(decoder, prefix);
            residentBytes = prefix.Length * sizeof(float);
        }
    }

    public AudioClip ToClip(long loopStart = 0, long? loopEnd = null) => prefix is not null && FrameCount <= BlockFrames
        ? AudioClip.TakeOwnership(SampleRate, Channels, prefix, loopStart, loopEnd) : AudioClip.Progressive(this, loopStart, loopEnd);
    internal Cursor CreateCursor() => new(this);
    private static int ReadBlock(IPcmDecoder decoder, float[] samples)
    {
        int offset = 0;
        while (offset < samples.Length)
        {
            int read = decoder.Read(samples, offset, samples.Length - offset);
            if (read == 0) break;
            if (read < 0 || read > samples.Length - offset) throw new InvalidDataException("Invalid PCM read count.");
            offset += read;
        }
        for (int i = 0; i < offset; i++) if (!float.IsFinite(samples[i])) throw new InvalidDataException("Nonfinite PCM sample.");
        return offset;
    }

    internal sealed class Cursor : IDisposable
    {
        private readonly ProgressiveAudio source;
        private readonly ConcurrentDictionary<long, float[]> pages = new();
        private readonly CancellationTokenSource cancellation = new();
        private readonly Task worker;
        private long requested, loopStart, loopEnd;
        private int looping, disposed;
        private Exception? failure;
        public Exception? Failure => Volatile.Read(ref failure);
        public Task Completion => worker;

        public Cursor(ProgressiveAudio source)
        {
            this.source = source;
            loopEnd = source.FrameCount;
            if (source.prefix is not null) pages[0] = source.prefix;
            worker = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        // Only atomics and dictionary reads are used by the callback. Decoder and page ownership stay on the worker.
        public void Request(long frame, bool repeat, long start, long end)
        {
            Volatile.Write(ref loopStart, start); Volatile.Write(ref loopEnd, end);
            Volatile.Write(ref looping, repeat ? 1 : 0); Volatile.Write(ref requested, frame);
        }
        public bool TrySample(long frame, int channel, out float sample)
        {
            if (pages.TryGetValue(frame / BlockFrames, out var page))
            {
                int offset = checked((int)(frame % BlockFrames) * source.Channels + (source.Channels == 1 ? 0 : channel));
                if (offset < page.Length) { sample = page[offset]; return true; }
            }
            sample = 0; return false;
        }
        public bool IsReady(long frame) => frame >= source.FrameCount || pages.ContainsKey(frame / BlockFrames);

        private void Run()
        {
            IPcmDecoder? decoder = null;
            long decoded = 0;
            var discard = new float[BlockFrames * source.Channels];
            Interlocked.Add(ref source.residentBytes, (long)discard.Length * sizeof(float));
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    long target = Volatile.Read(ref requested), start = Volatile.Read(ref loopStart);
                    long end = Volatile.Read(ref looping) != 0 ? Volatile.Read(ref loopEnd) : source.FrameCount;
                    var wanted = new List<long>(WindowBlocks);
                    long block = target / BlockFrames;
                    for (int i = 0; i < WindowBlocks; i++, block++)
                    {
                        if (block * BlockFrames >= end)
                        {
                            if (Volatile.Read(ref looping) == 0) break;
                            block = start / BlockFrames;
                        }
                        if (block * BlockFrames >= source.FrameCount) break;
                        if (wanted.Contains(block)) break;
                        wanted.Add(block);
                    }
                    foreach (long old in pages.Keys)
                        if (!wanted.Contains(old) && pages.TryRemove(old, out var removed) && !ReferenceEquals(removed, source.prefix))
                            Interlocked.Add(ref source.residentBytes, -(long)removed.Length * sizeof(float));
                    foreach (long index in wanted)
                    {
                        if (cancellation.IsCancellationRequested || Volatile.Read(ref requested) / BlockFrames != target / BlockFrames) break;
                        if (pages.ContainsKey(index)) continue;
                        if (index == 0 && source.prefix is not null) { pages[0] = source.prefix; continue; }
                        long first = index * BlockFrames;
                        if (decoder is null || decoded > first)
                        {
                            decoder?.Dispose(); decoder = source.open(); decoded = 0;
                        }
                        // Replaying from the beginning preserves synth effects and decoder EOS alignment exactly.
                        while (decoded < first && !cancellation.IsCancellationRequested)
                        {
                            if (Volatile.Read(ref requested) / BlockFrames != target / BlockFrames) break;
                            ReadBlock(decoder, discard); decoded += BlockFrames;
                        }
                        if (decoded != first || cancellation.IsCancellationRequested) break;
                        var pcm = new float[checked((int)Math.Min(BlockFrames, source.FrameCount - first) * source.Channels)];
                        int read = ReadBlock(decoder, pcm);
                        if (read < pcm.Length)
                        {
                            long missing = source.FrameCount - first - read / source.Channels;
                            source.PaddedFrames = Math.Max(source.PaddedFrames, missing);
                            if (missing > 8192) throw new InvalidDataException("PCM ends more than 8192 frames before its declared duration.");
                        }
                        decoded += pcm.Length / source.Channels;
                        pages[index] = pcm;
                        Interlocked.Add(ref source.residentBytes, (long)pcm.Length * sizeof(float));
                    }
                    cancellation.Token.WaitHandle.WaitOne(5);
                }
            }
            catch (Exception ex) { Volatile.Write(ref failure, ex); }
            finally
            {
                decoder?.Dispose();
                Interlocked.Add(ref source.residentBytes, -(long)discard.Length * sizeof(float));
                foreach (var page in pages.Values)
                    if (!ReferenceEquals(page, source.prefix)) Interlocked.Add(ref source.residentBytes, -(long)page.Length * sizeof(float));
                pages.Clear();
            }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            cancellation.Cancel();
            // No join on the control thread: a MIDI seek may be reconstructing a long effects history.
            _ = worker.ContinueWith(_ => cancellation.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
