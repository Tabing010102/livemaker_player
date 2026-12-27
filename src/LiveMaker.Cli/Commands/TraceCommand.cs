using System.Globalization;
using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Host;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Core.Vm.Automation;

namespace LiveMaker.Cli.Commands;

public sealed class TraceCommand : ICliCommand
{
    public string Name => "trace";
    public string Description => "Run a game headlessly with virtual time, automatic clicks and an implementation-gap summary.";
    public string Usage => "lmplayer trace <game.exe|directory> [--route FILE] [--route-until ID] [--route-after ID] [--route-report FILE] [--fresh] [--wall-seconds N] [--steps N] [--time-ms N] [--frame-ms N] [--click-ms N] [--choice N] [--choice-mode fixed|rotate|random] [--choice-prefix N,N,...] [--prefer-choice REGEX] [--seed N] [--fast] [--coverage FILE] [--stop-after-pages N] [--quiet-pages] [--show-text] [--events] [--instructions] [--instant-text] [--encoding NAME] [--lang LANG] [--translations DIR] [--save-dir DIR] [--save-mode game-data|player-data|game-native] [--save-at N] [--save-on-exit] [--save-slot N] [--load-slot N] [--script PATH]";
    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            string? path = null; var encoding = new LmEncoding(); long steps = 20000; long time = 300000;
            string? language = null, translationsDirectory = null, saveDirectory = null, startScript = null; SaveLocationMode? saveMode = null; long? saveAt = null; int saveSlot = 0; int? loadSlot = null;
            var frameMs = 16; var clickMs = 160; var choice = 0; var showText = false; var events = false; var instructions = false; var instant = false;
            string? coveragePath = null; bool fast = false, quietPages = false; long stopPages = long.MaxValue;
            var choiceMode = TraceChoiceMode.Fixed; uint seed = 0x4c4d3301;
            int[]? choicePrefix = null;
            string? preferChoice = null;
            bool saveOnExit = false;
            bool clickSpecified = false;
            string? routePath = null, routeReport = null, routeUntil = null, routeAfter = null;
            long wallSeconds = long.MaxValue;
            bool freshStart = false;
            for (var i = 0; i < arguments.Length; i++)
            {
                string Next() => ++i < arguments.Length ? arguments[i] : throw new ArgumentException("Missing option value.");
                switch (arguments[i])
                {
                    case "--steps": steps = Positive(Next()); break;
                    case "--route": routePath = Next(); break;
                    case "--fresh": freshStart = true; break;
                    case "--route-report": routeReport = Next(); break;
                    case "--route-until": routeUntil = Next(); break;
                    case "--route-after": routeAfter = Next(); break;
                    case "--wall-seconds": wallSeconds = Positive(Next()); break;
                    case "--time-ms": time = Positive(Next()); break;
                    case "--frame-ms": frameMs = checked((int)Positive(Next())); break;
                    case "--click-ms": clickMs = checked((int)Positive(Next())); clickSpecified = true; break;
                    case "--choice": choice = int.Parse(Next(), CultureInfo.InvariantCulture); if (choice < 0) throw new ArgumentException("Choice must be zero or greater."); break;
                    case "--choice-mode": choiceMode = Enum.TryParse<TraceChoiceMode>(Next(), true, out var mode) && Enum.IsDefined(mode) ? mode : throw new ArgumentException("Choice mode must be fixed, rotate or random."); break;
                    case "--seed": seed = uint.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--choice-prefix": choicePrefix = Next().Split(',').Select(s => int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray(); break;
                    case "--prefer-choice": preferChoice = Next(); break;
                    case "--coverage": coveragePath = Next(); break;
                    case "--fast": fast = true; instant = true; break;
                    case "--quiet-pages": quietPages = true; break;
                    case "--stop-after-pages": stopPages = Positive(Next()); break;
                    case "--show-text": showText = true; break;
                    case "--events": events = true; break;
                    case "--instructions": instructions = true; break;
                    case "--instant-text": instant = true; break;
                    case "--encoding": encoding = new(Next()); break;
                    case "--lang": language = Next(); break;
                    case "--translations": translationsDirectory = Next(); break;
                    case "--save-dir": saveDirectory = Next(); break;
                    case "--save-mode": saveMode = SaveLocationResolver.ParseMode(Next()) is { } parsed && parsed != SaveLocationMode.Custom ? parsed : throw new ArgumentException("--save-mode expects game-data, player-data or game-native."); break;
                    case "--script": startScript = Next(); break;
                    case "--save-at": saveAt = Positive(Next()); break;
                    case "--save-on-exit": saveOnExit = true; break;
                    case "--save-slot": saveSlot = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--load-slot": loadSlot = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    default:
                        if (arguments[i].StartsWith('-') || path is not null) throw new ArgumentException("Unknown or extra argument: " + arguments[i]);
                        path = arguments[i]; break;
                }
            }
            if (path is null) throw new ArgumentException("A game path is required.");
            var route = routePath is null ? null : PlayRoute.Load(routePath);
            if (routeAfter is not null)
            {
                int after = route is null ? -1 : Array.FindIndex(route.Steps, s => s.Id == routeAfter);
                if (after < 0 || loadSlot is null || after + 1 == route!.Steps.Length) throw new ArgumentException("--route-after requires --load-slot and a nonfinal route step ID.");
                route = route! with { Steps = route.Steps[(after + 1)..] };
            }
            if (routeUntil is not null)
            {
                int until = route is null ? -1 : Array.FindIndex(route.Steps, s => s.Id == routeUntil);
                if (until < 0) throw new ArgumentException("--route-until must name a step in --route.");
                route = route! with { Steps = route.Steps[..(until + 1)] };
            }
            if (route is not null) seed = route.Seed;
            var routeRunner = route is null ? null : new PlayRouteRunner(route);
            if (route is not null && startScript is not null) throw new ArgumentException("Formal routes start normally; --script cannot be combined with --route.");
            if (fast && !clickSpecified) clickMs = frameMs;
            if (saveSlot < 0 || loadSlot < 0) throw new ArgumentException("Slot numbers must be nonnegative.");
            var location = SaveLocationResolver.Resolve(path, saveDirectory, saveMode, freshStart,
                info: context.Output.WriteLine, warn: context.Error.WriteLine);
            using var files = GameFileSystem.Open(path, language, location.ResourceSaveDirectory, encoding: encoding.GameEncoding,
                translationsDirectory: translationsDirectory, dataDirectory: location.DataDirectory);
            var scripts = new VfsScriptSource(files, encoding);
            LocalizationReport? translation = null;
            if (language is not null)
            {
                using var source = GameSurveyFileSource.Open(files.Archive?.Path ?? files.GameDirectory, encoding.GameEncoding);
                var package = TranslationPackage.Load(files.LanguageDirectory(language), source, encoding.GameEncoding);
                translation = RuntimeTranslation.Install(package, files, scripts, encoding, source);
                foreach (var diagnostic in package.LoadReport.Diagnostics) context.Error.WriteLine(diagnostic);
            }
            var options = new VmOptions { InstantText = instant, TraceInstructions = instructions, CollectCoverage = true, RandomSeed = seed };
            using var vm = new LmVm(scripts, options, encoding) { Files = files };
            if (freshStart)
            {
                if (loadSlot is not null || File.Exists(location.SaveFilePath)) throw new ArgumentException("--fresh requires a new save directory and cannot load a slot.");
            }
            var saves = new VmSaveStore(encoding, location.DataDirectory, files.GameDirectory, importLegacy: !freshStart,
                saveFilePath: location.SaveFilePath, originalBackupPath: location.OriginalBackupPath);
            vm.AttachSaves(saves);
            var project = VmProjectLoader.Load(files, encoding);
            if (project is not null) vm.LoadProject(project);
            vm.Start(startScript ?? project?.InitialScript.Text ?? "ゲームメイン.lsb");
            if (loadSlot is { } slot)
            {
                context.Output.WriteLine($"load slot={slot} caption={vm.GetSaveCaption(slot)}");
                if (!vm.LoadGame(slot)) throw new InvalidDataException("Save slot does not exist.");
            }
            long dispatches = 0; long batches = 0; long budgetHits = 0;
            vm.Diagnostics.Trace += entry =>
            {
                if (entry.Kind == "dispatch") dispatches++;
                if (entry.Kind == "batch") batches++;
                if (entry.Kind == "suspected-loop") budgetHits++;
                if (entry.Kind == "page" && !quietPages) context.Output.WriteLine($"[{entry.TimeMs}ms] page {entry.Page} {entry.Location} chars={entry.Detail.Length}" + (showText ? " " + Operand.Escape(entry.Detail) : ""));
                else if (entry.Kind is "exception" or "suspected-loop" or "choice" || events && entry.Kind is "dispatch" or "batch" || instructions && entry.Kind == "cmd")
                    context.Output.WriteLine($"[{entry.TimeMs}ms] {entry.Kind} {Operand.Escape(entry.Detail)} sender={entry.Sender} @ {entry.Location}");
            };
            context.Output.WriteLine($"trace start={startScript ?? vm.Project?.InitialScript.Text ?? "ゲームメイン.lsb"} size={vm.Width}x{vm.Height} seed={vm.Options.RandomSeed} choice={choiceMode}:{choice} fast={fast} frameMs={frameMs} clickMs={clickMs}");
            var strategy = new TraceChoiceStrategy(choiceMode, choice, seed, choicePrefix, preferChoice);
            long nextClick = 0;
            var verifiedSave = false;
            long initialPages = vm.PageCount;
            var watch = Stopwatch.StartNew();
            for (long now = vm.Now; now <= time && vm.InstructionCount < steps && vm.PageCount - initialPages < stopPages; now += frameMs)
            {
                routeRunner?.Observe(vm);
                if (routeRunner?.Finished == true || watch.Elapsed.TotalSeconds >= wallSeconds) break;
                if (fast) vm.Input.KeysDown.Add(17); // The novel system owns CTRL skip, including its unskippable waits.
                if (now >= nextClick) { if (routeRunner is null) vm.AutoInput(strategy); else routeRunner.Input(vm); nextClick = now + clickMs; }
                if (routeRunner?.Failure is not null) break;
                var budget = Math.Min(vm.Options.InstructionsPerUpdate, steps - vm.InstructionCount);
                if (!verifiedSave && saveAt is { } milestone) budget = Math.Min(budget, Math.Max(1, milestone - vm.InstructionCount));
                vm.Update(now, (int)budget);
                if (!verifiedSave && saveAt is { } at && vm.InstructionCount >= at)
                {
                    var expected = vm.GetSaveFingerprint();
                    vm.SaveGame(saveSlot, "trace verification");
                    using var freshFiles = GameFileSystem.Open(path, language, location.ResourceSaveDirectory, encoding: encoding.GameEncoding,
                        translationsDirectory: translationsDirectory, dataDirectory: location.DataDirectory);
                    using var fresh = new LmVm(scripts, options, encoding) { Files = freshFiles };
                    fresh.AttachSaves(new(encoding, location.DataDirectory, saveFilePath: location.SaveFilePath));
                    if (project is not null) fresh.LoadProject(project);
                    if (!fresh.LoadGame(saveSlot) || fresh.GetSaveFingerprint() != expected)
                        throw new InvalidDataException("Fresh-VM save/load fingerprint mismatch.");
                    verifiedSave = true;
                    context.Output.WriteLine($"save-verify slot={saveSlot} steps={vm.InstructionCount} sha256={expected} result=equal @ {vm.Location}");
                }
                if (vm.State is VmState.Faulted or VmState.Terminated || vm.State == VmState.Completed && vm.PendingEventCount == 0) break;
            }
            watch.Stop();
            routeRunner?.Observe(vm);
            if (routeRunner is not null)
            {
                if (!routeRunner.Finished) routeRunner.Fail("Execution stopped before route completion: " + vm.State);
                context.Output.WriteLine($"route name={route!.Name} completed={routeRunner.Completed} nextStep={routeRunner.NextStep} failure={routeRunner.Failure}");
                if (routeReport is not null) routeRunner.WriteReport(routeReport);
            }
            if (saveOnExit && vm.State != VmState.Faulted) vm.SaveGame(saveSlot, "trace checkpoint");
            context.Output.WriteLine($"trace state={vm.State} steps={vm.InstructionCount} timeMs={vm.Now} pages={vm.PageCount} dispatches={dispatches} batches={batches} budgetHits={budgetHits} @ {vm.Location}");
            context.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"performance elapsedSeconds={watch.Elapsed.TotalSeconds:F3} stepsPerSecond={vm.InstructionCount / watch.Elapsed.TotalSeconds:F0} newPages={vm.PageCount - initialPages} pagesPerSecond={(vm.PageCount - initialPages) / watch.Elapsed.TotalSeconds:F3}"));
            var corpus = ScriptPaths(files).Select(p => (Path: p, Script: scripts.Load(p))).ToArray();
            var coverage = vm.Coverage!.Report(corpus, vm.Expressions.Evaluator.TextCacheHits, vm.Expressions.Evaluator.TextParseCount);
            foreach (var (label, dimension) in new[] { ("commands", coverage.Commands), ("compiledFunctions", coverage.CompiledFunctions),
                ("sourceFunctions", coverage.SourceFunctions), ("textEvents", coverage.TextEvents), ("scripts", coverage.Scripts), ("pageSegments", coverage.PageSegments) })
            {
                context.Output.WriteLine($"coverage {label}={dimension.Covered}/{dimension.Total}");
                if (label is not ("scripts" or "pageSegments") && dimension.Missing.Length > 0) context.Output.WriteLine("  not covered: " + string.Join(", ", dimension.Missing));
            }
            if (coveragePath is not null)
            {
                var report = new TraceReport(vm.State.ToString(), vm.InstructionCount, vm.PageCount, vm.Now, watch.Elapsed.TotalSeconds,
                    budgetHits, strategy.Accepted, vm.Location, coverage, vm.Diagnostics.Unimplemented.ToArray(), vm.Diagnostics.Errors.ToArray(), vm.GetExecutionStack(),
                    vm.Scene.Objects.Where(vm.IsInputAvailable).Select(o => new TraceObject(o.Name, o.Kind.ToString(), o.Get(PropertyType.PR_SOURCE).AsString(),
                        o.Get(PropertyType.PR_TEXT).AsString(), o.MenuItems.Where(i => i.Enabled && i.ImageVisible).Select(i => i.Name).ToArray())).ToArray())
                {
                    NewPages = vm.PageCount - initialPages,
                    ResourceNotices = vm.Diagnostics.ResourceNotices.ToArray(),
                    Route = routeRunner?.Result,
                    StopReason = vm.State is VmState.Faulted or VmState.Terminated or VmState.Completed ? vm.State.ToString()
                        : routeRunner?.Finished == true ? routeRunner.Completed ? "route-completed" : "route-failed"
                        : watch.Elapsed.TotalSeconds >= wallSeconds ? "wall-time-limit"
                        : vm.InstructionCount >= steps ? "instruction-limit" : vm.PageCount - initialPages >= stopPages ? "page-limit" : "virtual-time-limit"
                };
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(coveragePath))!);
                var json = new TraceJsonContext(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                File.WriteAllText(coveragePath, JsonSerializer.Serialize(report, json.TraceReport));
                context.Output.WriteLine("coverage JSON: " + Path.GetFullPath(coveragePath));
            }
            context.Output.WriteLine("unimplemented:");
            foreach (var missing in vm.Diagnostics.Unimplemented.OrderByDescending(m => m.Count).ThenBy(m => m.Kind, StringComparer.Ordinal).ThenBy(m => m.Name, StringComparer.Ordinal))
                context.Output.WriteLine($"  unimpl:{missing.Kind} {missing.Name} count={missing.Count} first={missing.FirstLocation}");
            if (vm.Diagnostics.Unimplemented.Count == 0) context.Output.WriteLine("  (none)");
            foreach (var notice in vm.Diagnostics.ResourceNotices)
                context.Output.WriteLine($"resource-notice:{notice.Kind} {notice.Source} @ {notice.Location}");
            if (translation is not null) foreach (var diagnostic in translation.Diagnostics.Distinct()) context.Error.WriteLine(diagnostic);
            if (saveAt is not null && !verifiedSave) { context.Error.WriteLine("Save verification step was not reached."); return 1; }
            return vm.State == VmState.Faulted || routeRunner?.Failure is not null ? 1 : 0;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        { context.Error.WriteLine($"{ex.Message}\nUsage: {Usage}"); return 2; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
        { context.Error.WriteLine(ex.Message); return 1; }
    }
    private static long Positive(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
        ? value : throw new ArgumentException("Limits and intervals must be positive integers.");
    internal static IEnumerable<string> ScriptPaths(GameFileSystem files) => VfsScriptSource.EnumeratePaths(files);
}

internal sealed record TraceReport(string State, long Instructions, long DisplayedPages, long VirtualTimeMs, double ElapsedSeconds,
    long BudgetHits, long Choices, ScriptLocation? StopLocation, VmCoverageReport Coverage, UnimplementedItem[] Unimplemented, VmTraceEntry[] Errors,
    VmFrameStatus[] Stack, TraceObject[] ActiveObjects)
{
    public long NewPages { get; init; }
    public string StopReason { get; init; } = "";
    public ResourceNotice[] ResourceNotices { get; init; } = [];
    public RouteResult? Route { get; init; }
}
internal sealed record TraceObject(string Name, string Kind, string Source, string Text, string[] Choices);
[JsonSerializable(typeof(TraceReport))]
internal partial class TraceJsonContext : JsonSerializerContext;
