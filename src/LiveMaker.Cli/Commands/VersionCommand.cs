using System.Reflection;

namespace LiveMaker.Cli.Commands;

public sealed class VersionCommand : ICliCommand
{
    public string Name => "version";

    public string Description => "Show the CLI version.";

    public string Usage => "lmplayer version";

    public int Execute(CommandContext context, string[] arguments)
    {
        if (arguments.Length != 0)
        {
            context.Error.WriteLine($"Usage: {Usage}");
            return 2;
        }

        var assembly = typeof(VersionCommand).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
        context.Output.WriteLine($"lmplayer {version}");
        return 0;
    }
}
