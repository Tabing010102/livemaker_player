using LiveMaker.Core.Verification;

namespace LiveMaker.Cli.Commands;

public sealed class VerifyCompareCommand : ICliCommand
{
    public string Name => "verify-compare";
    public string Description => "Compare native save observations and screenshots, detect incomplete suites, and emit JSON/Markdown/pixel diffs.";
    public string Usage => "lmplayer verify-compare <reference-results|image> <player-results|image> --output DIR [--kit DIR [--slot N [--all-variables]] | --images]";
    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            if (arguments.Length < 2) throw new ArgumentException("Two result directories are required.");
            string? kit = null, output = null; int? slot = null; bool images = false, all = false;
            for (int i = 2; i < arguments.Length; i++)
            {
                string Next() => ++i < arguments.Length ? arguments[i] : throw new ArgumentException("Missing option value.");
                switch (arguments[i])
                { case "--kit": kit = Next(); break; case "--output": output = Next(); break;
                    case "--images": images = true; break;
                    case "--all-variables": all = true; break;
                    case "--slot": if (!int.TryParse(Next(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)) throw new ArgumentException("Slot must be a nonnegative integer."); slot = number; break;
                    default: throw new ArgumentException("Unknown option: " + arguments[i]); }
            }
            if (output is null || !images && kit is null) throw new ArgumentException("--output and either --kit or --images are required.");
            if (images && (kit is not null || slot is not null)) throw new ArgumentException("--images cannot be combined with --kit/--slot.");
            if (all && (images || slot is null)) throw new ArgumentException("--all-variables requires --slot and a game context --kit.");
            var result = images ? VerificationComparer.CompareImageFiles(arguments[0], arguments[1], output)
                : VerificationComparer.Compare(arguments[0], arguments[1], kit!, output, slot, all);
            context.Output.WriteLine($"Equal={result.Equal}, Complete={result.Complete}, Values={result.ComparedValues}, Differences={result.Differences.Count}, Images={result.Images.Count}, Errors={result.Errors.Count}");
            foreach (var error in result.Errors) context.Error.WriteLine(error);
            context.Output.WriteLine(Path.GetFullPath(Path.Combine(output, "report.md"))); return result.Equal ? 0 : 1;
        }
        catch (ArgumentException ex) { context.Error.WriteLine(ex.Message + "\nUsage: " + Usage); return 2; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or System.Text.Json.JsonException)
        { context.Error.WriteLine(ex.Message); return 1; }
    }
}
