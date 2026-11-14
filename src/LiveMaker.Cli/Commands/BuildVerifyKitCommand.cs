using LiveMaker.Core.Verification;

namespace LiveMaker.Cli.Commands;

public sealed class BuildVerifyKitCommand : ICliCommand
{
    public string Name => "build-verify-kit";
    public string Description => "Build a native-runtime verification game and identical loose assets; never execute the native runtime.";
    public string Usage => "lmplayer build-verify-kit <empty-output-dir> --runtime <runtime-only.exe> [--sample-game DIR] [--official-dir DIR] [--modern-runtime EXE] [--media-dir DIR] [--native-log LiveLog.dll]";
    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            if (arguments.Length == 0) throw new ArgumentException("An output directory is required.");
            string? runtime = null, sample = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME"), official = Environment.GetEnvironmentVariable("LM_OFFICIAL_DIR");
            string? modern = null, media = null, log = null;
            for (int i = 1; i < arguments.Length; i++)
            {
                string Next() => ++i < arguments.Length ? arguments[i] : throw new ArgumentException("Missing option value.");
                switch (arguments[i])
                { case "--runtime": runtime = Next(); break; case "--sample-game": sample = Next(); break; case "--official-dir": official = Next(); break;
                  case "--modern-runtime": modern = Next(); break; case "--media-dir": media = Next(); break; case "--native-log": log = Next(); break; default: throw new ArgumentException("Unknown option: " + arguments[i]); }
            }
            if (runtime is null || sample is null) throw new ArgumentException("--runtime and --sample-game (or LM_SAMPLE_GAME) are required.");
            var manifest = VerificationKitBuilder.Build(new(arguments[0], runtime, sample, official, modern, media, log));
            context.Output.WriteLine($"Built {manifest.KitId}: {manifest.Experiments.Count} experiments, {manifest.Assets.Count} assets, {manifest.ExpectedScreenshots.Count} automatic captures.");
            context.Output.WriteLine("Native executable: " + Path.GetFullPath(Path.Combine(arguments[0], "native", "Verify.exe")));
            context.Output.WriteLine("Player input: " + Path.GetFullPath(Path.Combine(arguments[0], "loose"))); return 0;
        }
        catch (ArgumentException ex) { context.Error.WriteLine(ex.Message + "\nUsage: " + Usage); return 2; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException)
        { context.Error.WriteLine(ex.Message); return 1; }
    }
}
