using System.Globalization;
using System.Text.Json;
using LiveMaker.Core.Verification;

namespace LiveMaker.Cli.Commands;

public sealed class VerifySelectSlotCommand : ICliCommand
{
    public string Name => "verify-select-slot";
    public string Description => "Copy one native checkpoint to UI slot zero, retaining status/resources and unchanged state bytes.";
    public string Usage => "lmplayer verify-select-slot <input-save.dat> <new-save.dat> --slot N";
    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            if (arguments.Length != 4 || arguments[2] != "--slot" || !int.TryParse(arguments[3], NumberStyles.None, CultureInfo.InvariantCulture, out int slot))
                throw new ArgumentException(Usage);
            context.Output.WriteLine(JsonSerializer.Serialize(VerificationSaveInput.SelectSlot(arguments[0], arguments[1], slot))); return 0;
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or InvalidOperationException)
        { context.Error.WriteLine(error.Message); return 1; }
    }
}
