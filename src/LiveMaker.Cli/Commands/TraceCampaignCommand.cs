using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Cli.Commands;

public sealed class TraceSmokeCommand : ICliCommand
{
    public string Name => "trace-smoke";
    public string Description => "Initialize normally, then smoke every script (or selected script:label targets) from an isolated checkpoint.";
    public string Usage => "lmplayer trace-smoke <game> --report FILE [--target SCRIPT[:LABEL]] [--param TEXT] [--steps N] [--time-ms N] [--init-pages N] [--seed N]";
    public int Execute(CommandContext context, string[] arguments) => TraceCampaign.Run(context, arguments, false, Usage);
}

public sealed class TraceExploreCommand : ICliCommand
{
    public string Name => "trace-explore";
    public string Description => "Explore menu checkpoints, prioritizing branches with new scripts, source pages, commands and functions.";
    public string Usage => "lmplayer trace-explore <game> --report FILE [--wall-seconds N] [--steps N] [--time-ms N] [--corpus-size N] [--seed N] [--prefer-choice REGEX]";
    public int Execute(CommandContext context, string[] arguments) => TraceCampaign.Run(context, arguments, true, Usage);
}

internal static class TraceCampaign
{
    private sealed record Candidate(VmCheckpoint Checkpoint, int Choice, string Site, int Depth, long Priority, long Serial);
    public static int Run(CommandContext context, string[] arguments, bool explore, string usage)
    {
        try
        {
            string? path = null, reportPath = null, preference = null;
            var targets = new List<string>(); var parameters = new List<string>();
            long steps = explore ? 1_000_000 : 200_000, time = explore ? 600_000 : 180_000, wall = 1800;
            int capacity = 64, initPages = 1; uint seed = 123;
            for (int i = 0; i < arguments.Length; i++)
            {
                string Next() => ++i < arguments.Length ? arguments[i] : throw new ArgumentException("Missing option value.");
                long Number() => long.TryParse(Next(), NumberStyles.None, CultureInfo.InvariantCulture, out long n) && n > 0 ? n : throw new ArgumentException("Limits must be positive integers.");
                switch (arguments[i])
                {
                    case "--report": reportPath = Next(); break;
                    case "--target": targets.Add(Next()); break;
                    case "--param": parameters.Add(Next()); break;
                    case "--steps": steps = Number(); break;
                    case "--time-ms": time = Number(); break;
                    case "--wall-seconds": wall = Number(); break;
                    case "--corpus-size": capacity = checked((int)Number()); break;
                    case "--init-pages": initPages = checked((int)Number()); break;
                    case "--seed": seed = uint.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--prefer-choice": preference = Next(); break;
                    default:
                        if (path is not null || arguments[i].StartsWith('-')) throw new ArgumentException("Unknown argument: " + arguments[i]);
                        path = arguments[i]; break;
                }
            }
            if (path is null || reportPath is null) throw new ArgumentException("A game and --report FILE are required.");
            using var files = GameFileSystem.Open(path);
            var encoding = new LmEncoding(); var scripts = new VfsScriptSource(files, encoding);
            var corpus = TraceCommand.ScriptPaths(files).Select(p => (Path: p, Script: scripts.Load(p))).ToArray();
            var project = VmProjectLoader.Load(files, encoding);
            var options = new VmOptions { InstantText = true, CollectCoverage = true, RandomSeed = seed };
            LmVm Create()
            {
                var result = new LmVm(scripts, options, encoding) { Files = files };
                result.AttachSaves(new(encoding));
                if (project is not null) result.LoadProject(project);
                return result;
            }
            var watch = Stopwatch.StartNew(); var union = new VmCoverage();
            var runs = new List<CampaignRun>(); var curve = new List<CampaignPoint>();
            using var initial = Create(); initial.Start(project?.InitialScript.Text ?? "ゲームメイン.lsb");
            for (long now = 0; now <= 600_000 && initial.InstructionCount < 2_000_000; now += 16)
            {
                initial.Input.KeysDown.Add(17); initial.AutoInput(); initial.Update(now);
                if (Stopped(initial)) break;
                if (initial.PageCount >= initPages && initial.GetExecutionStack().All(f => !f.Event)) break;
            }
            if (initial.State == VmState.Faulted || initial.PageCount < initPages)
                throw new InvalidOperationException($"Initialization failed at {initial.Location}: {string.Join("; ", initial.Diagnostics.Errors.Select(e => e.Detail))}");
            var baseline = initial.CaptureCheckpoint(); union.MergeFrom(initial.Coverage!);
            context.Output.WriteLine($"initialized pages={initial.PageCount} steps={initial.InstructionCount} @ {initial.Location}");
            var queue = new List<Candidate>(); var sites = new Dictionary<string, int>(StringComparer.Ordinal);
            long serial = 0, pruned = 0, checkpoints = 0;
            if (explore) queue.Add(new(baseline, -1, "initial", 0, long.MaxValue, serial++));
            else if (targets.Count == 0) targets.AddRange(corpus.Select(s => s.Path));
            curve.Add(new(watch.Elapsed.TotalSeconds, 0, union.Counts, queue.Count));
            int iteration = 0;
            while (explore ? queue.Count > 0 && watch.Elapsed.TotalSeconds < wall : iteration < targets.Count)
            {
                Candidate? candidate = null;
                if (explore)
                {
                    // Age breaks novelty ties and every eighth turn explores the oldest pending branch.
                    candidate = iteration % 8 == 7 ? queue.MinBy(c => c.Serial)! : queue.OrderByDescending(c => c.Priority).ThenBy(c => c.Serial).First();
                    queue.Remove(candidate);
                }
                using var vm = Create();
                vm.RestoreCheckpoint(candidate?.Checkpoint ?? baseline);
                string target = candidate?.Site ?? targets[iteration];
                if (!explore)
                {
                    // A direct entry deliberately has no caller parameters or transient call-frame variables.
                    foreach (int depth in vm.Expressions.Variables.Entries.Where(e => e.OwnerDepth >= 0).Select(e => e.OwnerDepth).Distinct().ToArray())
                        vm.Expressions.Variables.ReturnFrom(depth);
                    foreach (var item in vm.Scene.Objects) item.TextPlayback?.Finish();
                    vm.Start(target, parameters);
                    vm.Input.Reset();
                }
                long budgetHits = 0, choices = 0, lastNovel = vm.Now, previousScore = 0;
                vm.Diagnostics.Trace += e => { if (e.Kind == "suspected-loop") budgetHits++; };
                long started = vm.Now; string stop = "virtual-time-limit";
                var strategy = new TraceChoiceStrategy(TraceChoiceMode.Random, seed: unchecked(seed + (uint)iteration), preferPattern: preference);
                int forced = candidate?.Choice ?? -1;
                if (forced >= 0) vm.Input.LeftDown = false;
                long parentScore = union.Counts.Score;
                var spawned = new List<Candidate>();
                for (long now = vm.Now; now - started <= time && vm.InstructionCount < steps; now += 16)
                {
                    if (explore && watch.Elapsed.TotalSeconds >= wall) { stop = "wall-time-limit"; break; }
                    vm.Input.KeysDown.Add(17);
                    vm.AutoInput((menu, items) =>
                    {
                        int chosen;
                        if (forced >= 0) { chosen = forced; forced = -1; }
                        else
                        {
                            chosen = strategy.Select(items);
                            if (explore && items.Count > 1)
                            {
                                var site = string.Join(" > ", vm.GetExecutionStack().Where(f => !f.Event).Select(f => $"{f.Script}@{f.NextInstruction}"))
                                    + " | " + menu.Name + " | " + string.Join("/", items.Select(i => i.Name));
                                int seen = sites.GetValueOrDefault(site);
                                // New content re-opens an already seen site; bounded revisits retain changing RPG state.
                                if (seen < 4 || vm.Coverage!.Counts.Score > previousScore + 100)
                                {
                                    sites[site] = seen + 1; checkpoints++;
                                    var checkpoint = vm.CaptureCheckpoint();
                                    for (int pick = 0; pick < items.Count; pick++) if (pick != chosen)
                                        spawned.Add(new(checkpoint, pick, site, (candidate?.Depth ?? 0) + 1, 0, serial++));
                                    previousScore = vm.Coverage!.Counts.Score;
                                }
                            }
                        }
                        choices++; strategy.Accept(); return chosen;
                    });
                    vm.Update(now, (int)Math.Min(vm.Options.InstructionsPerUpdate, steps - vm.InstructionCount));
                    if (Stopped(vm)) { stop = vm.State.ToString(); break; }
                    if (vm.Coverage!.Counts.Score > previousScore) { previousScore = vm.Coverage.Counts.Score; lastNovel = now; }
                    if (budgetHits >= 3) { stop = "suspected-nonyielding-loop"; break; }
                    if (now - lastNovel > 60_000) { stop = "coverage-stall"; break; }
                }
                if (vm.InstructionCount >= steps) stop = "instruction-limit";
                union.MergeFrom(vm.Coverage!);
                long gain = union.Counts.Score - parentScore;
                foreach (var branch in spawned) queue.Add(branch with { Priority = gain * 100 - branch.Depth });
                if (explore && !Stopped(vm) && stop is "instruction-limit" or "virtual-time-limit")
                    queue.Add(new(vm.CaptureCheckpoint(), -1, "continuation: " + target, candidate!.Depth + 1, gain * 100 + 1, serial++));
                if (queue.Count > capacity)
                {
                    var retained = queue.OrderByDescending(c => c.Priority).ThenBy(c => c.Serial).Take(capacity).ToList();
                    pruned += queue.Count - retained.Count; queue = retained;
                }
                var run = new CampaignRun(target, vm.State.ToString(), stop, vm.InstructionCount, vm.Now - started, choices, budgetHits,
                    vm.Coverage!.Counts, gain, vm.Location, vm.GetExecutionStack(), vm.Diagnostics.Errors.ToArray(), vm.Diagnostics.Unimplemented.ToArray())
                { ResourceNotices = vm.Diagnostics.ResourceNotices.ToArray() };
                runs.Add(run); iteration++;
                curve.Add(new(watch.Elapsed.TotalSeconds, iteration, union.Counts, queue.Count));
                context.Output.WriteLine($"run={iteration} state={run.State} stop={stop} steps={run.Instructions} gain={gain} scripts={union.Counts.Scripts} pages={union.Counts.PageSegments} target={target}");
                foreach (var error in run.Errors) context.Output.WriteLine($"  exception {error.Detail} @ {error.Location}");
                WriteReport();
            }
            WriteReport();
            return runs.Any(r => r.Errors.Length > 0) ? 1 : 0;

            void WriteReport()
            {
                var result = new CampaignReport(explore ? "coverage-guided" : "direct-entry-smoke", seed, watch.Elapsed.TotalSeconds,
                    steps, time, wall, checkpoints, pruned, union.Report(corpus), runs.ToArray(), curve.ToArray());
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
                var json = new CampaignJson(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                var temporary = reportPath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(result, json.CampaignReport));
                File.Move(temporary, reportPath, true);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        { context.Error.WriteLine(ex.Message + "\nUsage: " + usage); return 2; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
        { context.Error.WriteLine(ex.ToString()); return 1; }
    }
    private static bool Stopped(LmVm vm) => vm.State is VmState.Faulted or VmState.Terminated || vm.State == VmState.Completed && vm.PendingEventCount == 0;
}

internal sealed record CampaignRun(string Target, string State, string StopReason, long Instructions, long VirtualTimeMs,
    long Choices, long BudgetHits, CoverageCounts Coverage, long NoveltyScore, ScriptLocation? StopLocation, VmFrameStatus[] Stack,
    VmTraceEntry[] Errors, UnimplementedItem[] Unimplemented)
{
    public ResourceNotice[] ResourceNotices { get; init; } = [];
}
internal sealed record CampaignPoint(double ElapsedSeconds, int Runs, CoverageCounts Coverage, int PendingBranches);
internal sealed record CampaignReport(string Mode, uint Seed, double ElapsedSeconds, long StepsPerRun, long TimePerRunMs, long WallBudgetSeconds,
    long Checkpoints, long PrunedBranches, VmCoverageReport Coverage, CampaignRun[] Runs, CampaignPoint[] Curve);
[JsonSerializable(typeof(CampaignReport))]
internal partial class CampaignJson : JsonSerializerContext;
