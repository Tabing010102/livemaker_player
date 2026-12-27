namespace LiveMaker.Cli;

public sealed record CommandContext(
    TextWriter Output,
    TextWriter Error,
    IReadOnlyDictionary<string, ICliCommand> Commands,
    TextReader? Input = null);
