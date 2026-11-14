using LiveMaker.Core.Verification;

namespace LiveMaker.Cli.Commands;

public sealed class NativeCommandMapCommand : ICliCommand
{
    public string Name => "native-command-map";
    public string Description => "Write a LiveLog page/line-to-command sidecar without executing the native game.";
    public string Usage => "lmplayer native-command-map <game.exe> <command-map.json>";
    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            if (arguments.Length != 2) throw new ArgumentException(Usage);
            NativeCommandMap.WriteFromGame(arguments[1], arguments[0]); return 0;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException)
        { context.Error.WriteLine(error.Message); return 1; }
    }
}
