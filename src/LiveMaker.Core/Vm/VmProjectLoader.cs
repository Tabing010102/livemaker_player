using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Vm;

/// <summary>Shared project startup settings for headless and graphical hosts.</summary>
public static class VmProjectLoader
{
    public static LpbProject? Load(GameFileSystem files, LmEncoding encoding) => files.Exists("live.lpb")
        ? LpbProject.Read(files.ReadAllBytes("live.lpb"), encoding.GameEncoding)
        : files.Exists("live.lpr") ? LprProject.Read(files.ReadAllBytes("live.lpr"), encoding).ToProject() : null;
}
