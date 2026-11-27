namespace LiveMaker.Tests.TestSupport;

internal static class TestArtifacts
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void IsolatePlayerData()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LM_DATA_DIR")))
            Environment.SetEnvironmentVariable("LM_DATA_DIR", DirectoryFor("player-data"));
    }

    internal static string DirectoryFor(string category)
    {
        string? root = Environment.GetEnvironmentVariable("LM_TEST_OUTPUT");
        if (string.IsNullOrEmpty(root))
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
            root = directory is null ? Path.Combine(Path.GetTempPath(), "livemaker-tests") : Path.Combine(directory.FullName, "tmp", "p4-cmint");
        }
        string path = Path.Combine(root, category); Directory.CreateDirectory(path); return path;
    }
}
