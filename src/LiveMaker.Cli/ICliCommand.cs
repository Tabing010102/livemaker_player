namespace LiveMaker.Cli;

/// <summary>A command discovered from this assembly; implementations need a public parameterless constructor.</summary>
public interface ICliCommand
{
    string Name { get; }

    string Description { get; }

    string Usage { get; }

    /// <summary>Receives arguments after the command name. Returns 0 on success or 2 for invalid usage.</summary>
    int Execute(CommandContext context, string[] arguments);
}
