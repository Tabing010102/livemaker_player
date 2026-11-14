using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LiveMaker.Tests.Verification;

public sealed class NativeLaunchTests
{
    private static string VerificationDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, ".gitattributes"))) directory = directory.Parent;
        return Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Cannot find the repository."), "verification");
    }

    [Theory]
    [InlineData("Run-Session.ps1")]
    [InlineData("Run-Native.ps1")]
    public void LocaleEmulatorProfileIsWrittenBeforeLaunch(string script)
    {
        string text = File.ReadAllText(Path.Combine(VerificationDirectory(), script));
        int profile = text.IndexOf("\"$exe.le.config\"", StringComparison.Ordinal), launch = text.IndexOf("'-run'", StringComparison.Ordinal);
        // LEProc -run without <exe>.le.config opens LEGUI instead of starting the game.
        Assert.True(profile >= 0 && launch > profile, $"{script} must write the per-application LE profile before LEProc -run.");
        var body = Regex.Match(text[profile..launch], @"@'\r?\n(?<xml>.*?)\r?\n'@", RegexOptions.Singleline);
        Assert.True(body.Success, $"{script}: profile here-string not found.");
        var entry = Assert.Single(XDocument.Parse(body.Groups["xml"].Value).Root!.Element("Profiles")!.Elements("Profile"));
        foreach (string attribute in new[] { "Name", "Guid", "MainMenu" }) Assert.NotNull(entry.Attribute(attribute));
        Assert.Equal("ja-JP", entry.Element("Location")?.Value);
        Assert.Equal("Tokyo Standard Time", entry.Element("Timezone")?.Value);
        Assert.Equal("false", entry.Element("RunAsAdmin")?.Value);
        foreach (string element in new[] { "Parameter", "RedirectRegistry", "IsAdvancedRedirection", "RunWithSuspend" }) Assert.NotNull(entry.Element(element));
    }

    [Theory]
    [InlineData("Run-Session.ps1")]
    [InlineData("Run-Native.ps1")]
    public void NativeRunsLocateTheGameWindowAndKeepTheProcessHandle(string script)
    {
        string text = File.ReadAllText(Path.Combine(VerificationDirectory(), script));
        // Pre-2007 Delphi exposes a zero-size TApplication window as Process.MainWindowHandle.
        Assert.Contains("[NativeCapture]::GameWindow(", text, StringComparison.Ordinal);
        Assert.Contains("OrdinalIgnoreCase", text, StringComparison.Ordinal);
        Assert.Matches(@"\$null\s*=\s*\$(process|game)\.Handle", text);
        Assert.DoesNotContain("$_.Path -eq $exe", text, StringComparison.Ordinal);
        if (script == "Run-Native.ps1") Assert.DoesNotContain("MainWindowHandle", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptureHelperSkipsDelphiApplicationWindow()
    {
        string text = File.ReadAllText(Path.Combine(VerificationDirectory(), "NativeCapture.cs"));
        Assert.Contains("public static IntPtr GameWindow(int processId)", text, StringComparison.Ordinal);
        Assert.Contains("\"TApplication\"", text, StringComparison.Ordinal);
    }
}
