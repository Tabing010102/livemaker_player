using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace LiveMaker.Media.Video;

/// <summary>A seekable AVIOContext and demuxer. Each probe/worker owns one and its own read cursor.</summary>
internal sealed unsafe class FfmpegInput : IDisposable
{
    private sealed class Cursor(ReadOnlyMemory<byte> bytes) { public readonly ReadOnlyMemory<byte> Bytes = bytes; public int Offset; }
    private GCHandle cursor;
    private AVIOContext* io;
    private AVFormatContext* format;
    public AVFormatContext* Format => format;

    public FfmpegInput(ReadOnlyMemory<byte> data)
    {
        try
        {
            cursor = GCHandle.Alloc(new Cursor(data));
            const int size = 32 * 1024;
            var buffer = (byte*)ffmpeg.av_malloc(size);
            if (buffer == null) throw new OutOfMemoryException();
            io = ffmpeg.avio_alloc_context(buffer, size, 0, (void*)GCHandle.ToIntPtr(cursor),
                new() { Pointer = (nint)(delegate* unmanaged[Cdecl]<void*, byte*, int, int>)&Read }, default,
                new() { Pointer = (nint)(delegate* unmanaged[Cdecl]<void*, long, int, long>)&Seek });
            if (io == null) { ffmpeg.av_free(buffer); throw new OutOfMemoryException(); }
            format = ffmpeg.avformat_alloc_context();
            if (format == null) throw new OutOfMemoryException();
            format->pb = io; format->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;
            fixed (AVFormatContext** p = &format) Check(ffmpeg.avformat_open_input(p, null, null, null), "open media");
            Check(ffmpeg.avformat_find_stream_info(format, null), "read stream info");
        }
        catch { Dispose(); throw; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Read(void* opaque, byte* target, int size)
    {
        try
        {
            var c = (Cursor)GCHandle.FromIntPtr((nint)opaque).Target!;
            int count = Math.Min(size, c.Bytes.Length - c.Offset);
            if (count == 0) return ffmpeg.AVERROR_EOF;
            c.Bytes.Span.Slice(c.Offset, count).CopyTo(new Span<byte>(target, count)); c.Offset += count; return count;
        }
        catch { return -ffmpeg.EINVAL; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static long Seek(void* opaque, long offset, int whence)
    {
        try
        {
            var c = (Cursor)GCHandle.FromIntPtr((nint)opaque).Target!;
            whence &= ~ffmpeg.AVSEEK_FORCE;
            if (whence == ffmpeg.AVSEEK_SIZE) return c.Bytes.Length;
            long pos = whence switch { 0 => offset, 1 => checked(c.Offset + offset), 2 => checked(c.Bytes.Length + offset), _ => -1 };
            if (pos < 0 || pos > c.Bytes.Length) return -ffmpeg.EINVAL;
            return c.Offset = (int)pos;
        }
        catch { return -ffmpeg.EINVAL; }
    }

    // Divide last: e.g. tick 30 at 1/30 is exactly 1000 ms, not 1000.0000000000001 (a future frame).
    internal static double Milliseconds(long timestamp, AVRational timeBase) => timestamp * (1000.0 * timeBase.num) / timeBase.den;
    internal static int Check(int code, string operation)
    {
        if (code >= 0) return code;
        byte* error = stackalloc byte[256];
        ffmpeg.av_strerror(code, error, 256);
        throw new InvalidDataException($"FFmpeg {operation}: {Marshal.PtrToStringUTF8((nint)error)} ({code}).");
    }

    public void Dispose()
    {
        if (format != null) fixed (AVFormatContext** p = &format) ffmpeg.avformat_close_input(p);
        if (io != null)
        {
            // libavformat can replace the AVIO buffer while probing. Free the current pointer.
            ffmpeg.av_freep(&io->buffer);
            fixed (AVIOContext** p = &io) ffmpeg.avio_context_free(p);
        }
        if (cursor.IsAllocated) cursor.Free();
    }
}
