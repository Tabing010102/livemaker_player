using System.Collections.Concurrent;

namespace LiveMaker.Media.Audio;

/// <summary>A forward-only decoder, owned exclusively by a prefetch worker.</summary>
public interface IPcmDecoder : IDisposable
{
    int Read(float[] samples, int offset, int count);
}

public interface ISeekablePcmDecoder : IPcmDecoder
{
    void Seek(long frame);
    // MIDI event chase deliberately differs from continuous synthesis at a loop point.
    bool CanSeekForLoop => false;
}

/// <summary>Header-derived timeline and a bounded, independently seekable PCM window per voice.</summary>
public sealed class ProgressiveAudio
{
    public const int BlockFrames = 4096;
    public const int WindowBlocks = 24;
    private readonly Func<IPcmDecoder> open;
    private readonly float[]? prefix;
    private readonly bool nativeSeek;
    private readonly Action<string>? diagnostic;
    internal long RetainedSourceBytes { get; }
    private long residentBytes;
    public long PaddedFrames { get; internal set; }
    public long ResidentBytes => Interlocked.Read(ref residentBytes);
    public int SampleRate { get; }
    public int Channels { get; }
    public long FrameCount { get; }

    public ProgressiveAudio(int sampleRate, int channels, long frames, Func<IPcmDecoder> open, bool warmStart = true, bool nativeSeek = false,
        long retainedSourceBytes = 0, Action<string>? diagnostic = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (sampleRate is < 1 or > 384000 || channels is not (1 or 2) || frames < 0) throw new ArgumentOutOfRangeException(nameof(frames));
        SampleRate = sampleRate; Channels = channels; FrameCount = frames; this.open = open; this.nativeSeek = nativeSeek;
        RetainedSourceBytes = retainedSourceBytes; this.diagnostic = diagnostic;
        if (warmStart && frames > 0)
        {
            using var decoder = open();
            prefix = new float[checked((int)Math.Min(frames, BlockFrames) * channels)];
            ReadBlock(decoder, prefix);
            residentBytes = prefix.Length * sizeof(float);
        }
    }

    public AudioClip ToClip(long loopStart = 0, long? loopEnd = null) => !nativeSeek && prefix is not null && FrameCount <= BlockFrames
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
        private sealed record Page(float[] Samples, SeekRequest? Seek);
        private sealed record SeekRequest(long Frame);
        private readonly ConcurrentDictionary<long, Page> pages = new();
        private SeekRequest? seekRequest;
        private readonly AutoResetEvent changed = new(false);
        private readonly Task worker;
        private long requestedBlock, loopStart, loopEnd;
        private int looping, disposed, requestRevision, passes;
        internal int PrefetchPasses => Volatile.Read(ref passes);
        private bool Stopping => Volatile.Read(ref disposed) != 0;
        private Exception? failure;
        public Exception? Failure => Volatile.Read(ref failure);
        public Task Completion => worker;

        public Cursor(ProgressiveAudio source)
        {
            this.source = source;
            loopEnd = source.FrameCount;
            if (source.prefix is not null) pages[0] = new(source.prefix, null);
            worker = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        // Mixer controls serialize the producers. Publish the complete request before signaling;
        // no managed lock or allocation in the audio callback, no signal for movement inside a block.
        public void Request(long frame, bool repeat, long start, long end)
        {
            long block = frame / BlockFrames; int loop = repeat ? 1 : 0;
            if (block == requestedBlock && loop == looping && start == loopStart && end == loopEnd) return;
            Volatile.Write(ref loopStart, start); Volatile.Write(ref loopEnd, end);
            Volatile.Write(ref looping, loop); Volatile.Write(ref requestedBlock, block);
            Signal();
        }
        public void Seek(long frame)
        {
            if (source.nativeSeek) Volatile.Write(ref seekRequest, new(frame));
            Signal();
        }
        private void Signal() { Interlocked.Increment(ref requestRevision); changed.Set(); }
        public bool TrySample(long frame, int channel, out float sample)
        {
            if (pages.TryGetValue(frame / BlockFrames, out var page) && ReferenceEquals(page.Seek, Volatile.Read(ref seekRequest)))
            {
                int offset = checked((int)(frame % BlockFrames) * source.Channels + (source.Channels == 1 ? 0 : channel));
                if (offset < page.Samples.Length) { sample = page.Samples[offset]; return true; }
            }
            sample = 0; return false;
        }
        public bool IsReady(long frame) => frame >= source.FrameCount || pages.TryGetValue(frame / BlockFrames, out var page) && ReferenceEquals(page.Seek, Volatile.Read(ref seekRequest));

        private void Run()
        {
            IPcmDecoder? decoder = null;
            long decoded = 0;
            SeekRequest? activeSeek = null;
            var discard = new float[BlockFrames * source.Channels];
            var wanted = new List<long>(WindowBlocks);
            var resident = new List<long>(WindowBlocks);
            if (source.prefix is not null) resident.Add(0);
            int handled = -1;
            Interlocked.Add(ref source.residentBytes, (long)discard.Length * sizeof(float));
            try
            {
                while (!Stopping)
                {
                    int revision = Volatile.Read(ref requestRevision);
                    if (revision == handled) { changed.WaitOne(); continue; }
                    handled = revision; Interlocked.Increment(ref passes);
                    var pendingSeek = Volatile.Read(ref seekRequest);
                    if (!ReferenceEquals(activeSeek, pendingSeek))
                    {
                        activeSeek = pendingSeek;
                        foreach (long old in resident) RemovePage(old);
                        resident.Clear();
                        decoder ??= source.open();
                        var seekable = (ISeekablePcmDecoder)decoder;
                        // Sample-preserving decoders can fill the whole page, including samples a loop may revisit.
                        decoded = activeSeek!.Frame;
                        if (seekable.CanSeekForLoop) decoded -= decoded % BlockFrames;
                        seekable.Seek(decoded);
                    }
                    long block = Volatile.Read(ref requestedBlock), start = Volatile.Read(ref loopStart);
                    bool repeat = Volatile.Read(ref looping) != 0;
                    long end = repeat ? Volatile.Read(ref loopEnd) : source.FrameCount;
                    wanted.Clear();
                    for (int i = 0; i < WindowBlocks; i++, block++)
                    {
                        if (block * BlockFrames >= end)
                        {
                            if (!repeat) break;
                            block = start / BlockFrames;
                        }
                        if (block * BlockFrames >= source.FrameCount) break;
                        if (wanted.Contains(block)) break;
                        wanted.Add(block);
                    }
                    for (int i = resident.Count - 1; i >= 0; i--)
                        if (!wanted.Contains(resident[i])) { RemovePage(resident[i]); resident.RemoveAt(i); }
                    foreach (long index in wanted)
                    {
                        if (Stopping || revision != Volatile.Read(ref requestRevision)) break;
                        if (pages.ContainsKey(index)) continue;
                        if (index == 0 && source.prefix is not null && activeSeek is null) { pages[0] = new(source.prefix, null); resident.Add(0); continue; }
                        long first = index * BlockFrames;
                        bool partialSeekPage = activeSeek is not null && first <= activeSeek.Frame && activeSeek.Frame < first + BlockFrames && decoded == activeSeek.Frame;
                        if (decoder is null || decoded > first && !partialSeekPage)
                        {
                            if (decoder is ISeekablePcmDecoder { CanSeekForLoop: true } loopingDecoder)
                            { loopingDecoder.Seek(first); decoded = first; }
                            else { decoder?.Dispose(); decoder = source.open(); decoded = 0; }
                        }
                        // Large gaps can chase MIDI state; forward-only codecs retain exact PCM reconstruction.
                        if (decoded + BlockFrames < first && decoder is ISeekablePcmDecoder seekable)
                        { seekable.Seek(first); decoded = first; }
                        while (decoded < first && !Stopping)
                        {
                            if (revision != Volatile.Read(ref requestRevision)) break;
                            ReadBlock(decoder, discard); decoded += BlockFrames;
                        }
                        if (decoded != first && !partialSeekPage || Stopping) break;
                        var pcm = new float[checked((int)Math.Min(BlockFrames, source.FrameCount - first) * source.Channels)];
                        int leading = partialSeekPage ? checked((int)(decoded - first) * source.Channels) : 0;
                        int read = leading == 0 ? ReadBlock(decoder, pcm) : leading + decoder.Read(pcm, leading, pcm.Length - leading);
                        if (read < pcm.Length)
                        {
                            long missing = source.FrameCount - first - read / source.Channels;
                            source.PaddedFrames = Math.Max(source.PaddedFrames, missing);
                            if (missing > 8192) throw new InvalidDataException("PCM ends more than 8192 frames before its declared duration.");
                        }
                        decoded = first + pcm.Length / source.Channels;
                        pages[index] = new(pcm, activeSeek);
                        resident.Add(index);
                        Interlocked.Add(ref source.residentBytes, (long)pcm.Length * sizeof(float));
                    }
                }
            }
            catch (Exception ex) { Volatile.Write(ref failure, ex); source.diagnostic?.Invoke(ex.Message); }
            finally
            {
                decoder?.Dispose();
                Interlocked.Add(ref source.residentBytes, -(long)discard.Length * sizeof(float));
                foreach (long index in resident) RemovePage(index);
            }
        }
        private void RemovePage(long index)
        {
            if (pages.TryRemove(index, out var page) && !ReferenceEquals(page.Samples, source.prefix))
                Interlocked.Add(ref source.residentBytes, -(long)page.Samples.Length * sizeof(float));
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            changed.Set();
            // No join on the control thread: a MIDI seek may be reconstructing a long effects history.
            _ = worker.ContinueWith(_ => changed.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
