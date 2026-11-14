using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Verification;

public sealed class BatchLauncherTests
{
    private static string RepositoryDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, ".gitattributes"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Cannot find the repository containing the batch templates.");
    }

    [Fact]
    public void AllRepositoryBatchFilesUseAsciiAndCrLf()
    {
        string root = RepositoryDirectory();
        var files = Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(path => Path.GetExtension(path).Equals(".cmd", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".bat", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.NotEmpty(files);
        foreach (string path in files)
        {
            byte[] bytes = File.ReadAllBytes(path); string relative = Path.GetRelativePath(root, path);
            Assert.True(bytes.Length >= 2 && bytes.All(value => value < 128), $"{relative} must contain ASCII only, without a BOM.");
            Assert.True(bytes[^2] == '\r' && bytes[^1] == '\n', $"{relative} must end with CRLF.");
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == '\r') Assert.True(i + 1 < bytes.Length && bytes[i + 1] == '\n', $"{relative}: bare CR at byte {i}.");
                if (bytes[i] == '\n') Assert.True(i > 0 && bytes[i - 1] == '\r', $"{relative}: bare LF at byte {i}.");
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public async Task CmdLauncherForwardsArgumentsAndExitCodeWithClosedInput(int exitCode)
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Requires Windows cmd.exe and PowerShell 7.");
        string root = Path.GetFullPath(TestArtifacts.DirectoryFor("verification/launcher-" + Guid.NewGuid().ToString("N")));
        try
        {
            string kit = Path.Combine(root, "kit 中文 with spaces"), output = Path.Combine(root, "output 中文 with spaces");
            Directory.CreateDirectory(Path.Combine(kit, "scripts"));
            string launcher = Path.Combine(kit, "开始验证.cmd");
            File.Copy(Path.Combine(RepositoryDirectory(), "verification", "Start-Verification.cmd"), launcher);
            // Exercise the real batch template with a harmless PowerShell entry point, not a game runtime.
            File.WriteAllText(Path.Combine(kit, "scripts", "Start-Verification.ps1"), $$"""
                param([string]$Kit, [switch]$DryRun, [string]$Only, [string]$Output)
                New-Item -ItemType Directory -Force $Output | Out-Null
                @{kit=$Kit;dryRun=[bool]$DryRun;only=$Only;output=$Output} | ConvertTo-Json | Set-Content "$Output/invoked.json" -Encoding utf8
                exit {{exitCode}}
                """, new UTF8Encoding(false));
            var start = new ProcessStartInfo("cmd.exe")
            {
                Arguments = $"/c \"\"{launcher}\" -DryRun -Only automatic -Output \"{output}\"\"",
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token); var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                string log = await stdout + await stderr;
                Assert.True(process.ExitCode == exitCode, $"Expected exit {exitCode}, got {process.ExitCode}: {log}");
                using var invocation = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "invoked.json")));
                var value = invocation.RootElement;
                Assert.Equal(kit, Path.TrimEndingDirectorySeparator(Path.GetFullPath(value.GetProperty("kit").GetString()!)));
                Assert.True(value.GetProperty("dryRun").GetBoolean());
                Assert.Equal("automatic", value.GetProperty("only").GetString());
                Assert.Equal(output, value.GetProperty("output").GetString());
            }
            finally { if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(); } }
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
