namespace LiveMaker.Cli.Commands;

public sealed class HelpCommand : ICliCommand
{
    public string Name => "help";

    public string Description => "Show all commands or help for one command.";

    public string Usage => "lmplayer help [command]";

    public int Execute(CommandContext context, string[] arguments)
    {
        if (arguments.Length > 1)
        {
            context.Error.WriteLine($"Usage: {Usage}");
            return 2;
        }

        if (arguments.Length == 1)
        {
            if (!context.Commands.TryGetValue(arguments[0], out var command))
            {
                context.Error.WriteLine($"Unknown command '{arguments[0]}'. Run 'lmplayer help' to list commands.");
                return 2;
            }

            context.Output.WriteLine($"Usage: {command.Usage}");
            context.Output.WriteLine(command.Description);
            return 0;
        }

        context.Output.WriteLine("LiveMaker 3 tools and player");
        context.Output.WriteLine("Usage: lmplayer <command> [arguments]");
        context.Output.WriteLine();
        context.Output.WriteLine("Commands:");
        foreach (var command in context.Commands.Values.OrderBy(command => command.Name, StringComparer.Ordinal))
        {
            context.Output.WriteLine($"  {command.Name,-16} {command.Description}");
        }

        context.Output.WriteLine();
        context.Output.WriteLine("Use 'lmplayer help <command>' or 'lmplayer <command> --help' for details.");
        return 0;
    }
}
