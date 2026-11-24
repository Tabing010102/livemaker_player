namespace LiveMaker.Tests.TestSupport;

public static class TestResources
{
    public static string SampleGameDirectory => RequireEnvironmentDirectory("LM_SAMPLE_GAME");

    public static string OfficialDirectory => RequireEnvironmentDirectory("LM_OFFICIAL_DIR");

    public static string SampleExtractDirectory => RequireEnvironmentDirectory("LM_SAMPLE_EXTRACT");

    public static string DrillGame(string id)
    {
        string root = RequireEnvironmentDirectory("LM_DRILL_DIR");
        return Directory.EnumerateFiles(Directory.EnumerateDirectories(root, id + " *").Single(), "*.exe", SearchOption.AllDirectories)
            .Single(p => !Path.GetFileName(p).Equals("Install.exe", StringComparison.OrdinalIgnoreCase));
    }

    public static string FixturesDirectory => Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static string FixturePath(params string[] segments) => Path.Combine([FixturesDirectory, .. segments]);

    /// <summary>Call inside a test body so xUnit can report unavailable optional data as a dynamic skip.</summary>
    public static string RequireEnvironmentDirectory(string variableName)
    {
        var directory = Environment.GetEnvironmentVariable(variableName);
        if (string.IsNullOrWhiteSpace(directory))
        {
            Assert.Skip($"Set {variableName} to run this test with external resources.");
        }

        if (!Directory.Exists(directory))
        {
            Assert.Skip($"{variableName} directory does not exist: {directory}");
        }

        return Path.GetFullPath(directory);
    }
}
