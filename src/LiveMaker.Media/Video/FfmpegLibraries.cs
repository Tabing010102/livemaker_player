using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace LiveMaker.Media.Video;

// AutoGen caches its function delegates process-wide. Publish exactly one validated, immutable set of handles.
// Its stock Windows resolver uses ANSI LoadLibrary and the default DLL dependency search path.
internal sealed unsafe class FfmpegLibraries(Dictionary<string, nint> handles) : IFunctionResolver
{
    private static readonly object Gate = new();
    private static string? loadedDirectory;
    internal static IReadOnlyList<string> LoadedFiles { get; private set; } = [];

    internal static string? Initialize(string directory)
    {
        lock (Gate)
        {
            var libraries = new Dictionary<string, nint>();
            var paths = new List<string>();
            try
            {
                directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
                if (loadedDirectory is not null)
                    return string.Equals(directory, loadedDirectory, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                        ? null : $"FFmpeg already loaded from {loadedDirectory}; cannot switch to {directory} in this process.";

                Load("avutil", ffmpeg.LIBAVUTIL_VERSION_MAJOR, ffmpeg.LIBAVUTIL_VERSION_MINOR);
                Load("swresample", ffmpeg.LIBSWRESAMPLE_VERSION_MAJOR, ffmpeg.LIBSWRESAMPLE_VERSION_MINOR);
                Load("avcodec", ffmpeg.LIBAVCODEC_VERSION_MAJOR, ffmpeg.LIBAVCODEC_VERSION_MINOR);
                Load("avformat", ffmpeg.LIBAVFORMAT_VERSION_MAJOR, ffmpeg.LIBAVFORMAT_VERSION_MINOR);
                Load("swscale", ffmpeg.LIBSWSCALE_VERSION_MAJOR, ffmpeg.LIBSWSCALE_VERSION_MINOR);

                ffmpeg.RootPath = directory;
                DynamicallyLoadedBindings.FunctionResolver = new FfmpegLibraries(libraries);
                loadedDirectory = directory;
                LoadedFiles = paths.ToArray();
                return null;

                void Load(string name, int major, int minor)
                {
                    string file = OperatingSystem.IsWindows() ? $"{name}-{major}.dll" : OperatingSystem.IsMacOS() ? $"lib{name}.{major}.dylib" : $"lib{name}.so.{major}";
                    var handle = NativeLibrary.Load(Path.Combine(directory, file), typeof(FfmpegLibraries).Assembly,
                        DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32);
                    libraries.Add(name, handle);
                    paths.Add(Path.Combine(directory, file));
                    uint abi = ((delegate* unmanaged[Cdecl]<uint>)NativeLibrary.GetExport(handle, name + "_version"))();
                    if (abi >> 16 != major || ((abi >> 8) & 255) < minor)
                        throw new NotSupportedException($"{file}: ABI {abi >> 16}.{(abi >> 8) & 255}, expected {major}.{minor} or newer minor.");
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or NotSupportedException or ArgumentException or IOException)
            {
                foreach (var handle in libraries.Values.Reverse()) NativeLibrary.Free(handle);
                return $"Optional FFmpeg backend unavailable ({directory}): {ex.Message}";
            }
        }
    }

    public T GetFunctionDelegate<T>(string libraryName, string functionName, bool throwOnError = true)
        => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handles[libraryName], functionName));
}
