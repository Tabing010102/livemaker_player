namespace LiveMaker.Cli;

public static class CliApplication
{
    public static int Run(string[] arguments, TextWriter output, TextWriter error)
    {
        var commands = typeof(CliApplication).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && !type.IsInterface && typeof(ICliCommand).IsAssignableFrom(type))
            .Select(type => (ICliCommand)Activator.CreateInstance(type)!)
            .ToDictionary(command => command.Name, StringComparer.Ordinal);
        var context = new CommandContext(output, error, commands, Console.In);
        var name = arguments.Length == 0 ? "help" : arguments[0];
        name = name switch
        {
            "--help" or "-h" => "help",
            "--version" or "-v" => "version",
            _ => name,
        };

        if (!commands.TryGetValue(name, out var command))
        {
            error.WriteLine($"Unknown command '{name}'. Run 'lmplayer help' to list commands.");
            return 2;
        }

        if (arguments.Length == 2 && arguments[1] is "--help" or "-h")
        {
            return commands["help"].Execute(context, [name]);
        }

        return command.Execute(context, arguments.Length == 0 ? [] : arguments[1..]);
    }
}
