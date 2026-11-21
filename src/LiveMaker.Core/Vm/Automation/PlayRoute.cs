using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm.Automation;

public sealed record PlayRoute
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "route";
    public uint Seed { get; set; } = 0x4c4d3301;
    public long StepTimeoutMs { get; set; } = 600_000;
    public int? DefaultChoice { get; set; }
    public RouteStep[] Steps { get; set; } = [];
    public RouteStep[] Rules { get; set; } = [];
    public RouteVariable[] Watches { get; set; } = [];
    public static PlayRoute Load(string path) => Parse(File.ReadAllText(path));
    public static PlayRoute Parse(string json)
    {
        var route = JsonSerializer.Deserialize(json, RouteJson.Default.PlayRoute) ?? throw new InvalidDataException("Empty route.");
        if (route.Version != 1 || route.Steps is null or { Length: 0 } || route.Rules is null || route.Watches is null || route.StepTimeoutMs <= 0 || route.DefaultChoice < 0)
            throw new InvalidDataException("Route requires version 1, steps and positive timeouts.");
        if (route.Steps.Concat(route.Rules).Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != route.Steps.Length + route.Rules.Length)
            throw new InvalidDataException("Route IDs must be unique.");
        foreach (var step in route.Steps.Concat(route.Rules))
        {
            if (string.IsNullOrWhiteSpace(step.Id) || step.TimeoutMs <= 0 || step.Slot < 0 || step.Index < 0 || step.Key is < 0 or > 255)
                throw new InvalidDataException("Invalid route step: " + step.Id);
            bool valid = step.Action switch
            {
                "select" => step.Select is not null ^ step.Index is not null,
                "wait" or "stop" => step.When is not null,
                "text" => step.Target is not null && step.Text is not null,
                "button" => step.Target is not null,
                "key" => step.Key is not null,
                _ => false
            };
            if (!valid) throw new InvalidDataException("Invalid route action: " + step.Id);
            if (step.BeforeSelect && (step.Action != "select" || step.Slot is null || route.Rules.Contains(step))) throw new InvalidDataException("BeforeSelect needs an ordered choice and a slot: " + step.Id);
            if (route.Rules.Contains(step) && step.Action != "select") throw new InvalidDataException("Route rules must select menu items.");
            if (step.Pattern && step.Select is { } pattern) _ = Match(pattern, "");
            if (step.When is { } when && (when.Variables is null || when.Command < 0 || when.Page < 0 || when.WaitPc < 0 || when.NextPc < 0 ||
                when.NextPc is not null && when.WaitPc is not null ||
                (when.Command is not null || when.Page is not null || when.WaitPc is not null || when.NextPc is not null) && when.Script is null || when.Source is not null && when.Component is null))
                throw new InvalidDataException("Invalid route condition: " + step.Id);
        }
        if (route.Steps[..^1].Any(s => s.Action == "stop")) throw new InvalidDataException("Only the last route step may stop.");
        return route;
    }
    internal static bool Match(string pattern, string text) => Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}

public sealed record RouteStep
{
    public string Id { get; set; } = "";
    public string Action { get; set; } = "select";
    public RouteCondition? When { get; set; }
    public string? Select { get; set; }
    public bool Pattern { get; set; }
    public int? Index { get; set; }
    public string? Target { get; set; }
    public string? Text { get; set; }
    public int? Key { get; set; }
    public int? Slot { get; set; }
    public bool BeforeSelect { get; set; }
    public long? TimeoutMs { get; set; }
}

public sealed record RouteCondition
{
    public string? Script { get; set; }
    public int? Command { get; set; }
    public int? Page { get; set; }
    /// <summary>PC of a suspended Wait on the current frame, independent of message-source Command/Page.</summary>
    public int? WaitPc { get; set; }
    /// <summary>Next instruction of the active, unsuspended script (e.g. callee entry before it creates controls).</summary>
    public int? NextPc { get; set; }
    public string? Menu { get; set; }
    public string? MenuSource { get; set; }
    public string? HasChoice { get; set; }
    public string? Component { get; set; }
    public string? Source { get; set; }
    public string? Text { get; set; }
    public RouteVariable[] Variables { get; set; } = [];
    public bool Matches(LmVm vm, SceneObject? menu = null, IReadOnlyList<MenuItem>? items = null)
    {
        if (Menu is not null && menu?.Name != Menu || MenuSource is not null && menu?.Get(PropertyType.PR_SOURCE).AsString() != MenuSource ||
            HasChoice is not null && items?.Any(i => i.Name == HasChoice) != true) return false;
        if (Script is not null)
        {
            bool same(string path) => path.Equals(Script, StringComparison.OrdinalIgnoreCase);
            if (Command is not null || Page is not null)
            {
                if (!vm.Scene.Objects.Any(o => vm.Scene.InPrimary(o) && o.TextPlayback is { } t && same(t.Origin.Script) &&
                    (Command is null || t.Origin.Instruction == Command) && (Page is null || t.PageIndex == Page))) return false;
            }
            else if (WaitPc is null && NextPc is null && !vm.GetExecutionStack().Any(f => same(f.Script))) return false;
            if (NextPc is { } next && !(vm.GetExecutionStack().LastOrDefault() is { WaitKind: null } active && same(active.Script) && active.NextInstruction == next)) return false;
            if (WaitPc is { } pc && !(vm.GetExecutionStack().LastOrDefault() is { WaitKind: "Wait" } top && same(top.Script) && top.NextInstruction - 1 == pc)) return false;
        }
        if (Component is not null && (vm.Scene.Find(Component) is not { } component || !vm.Scene.InPrimary(component) ||
            !component.Get(PropertyType.PR_VISIBLE).AsBool() || Source is not null && component.Get(PropertyType.PR_SOURCE).AsString() != Source)) return false;
        if (Text is not null && !vm.Scene.Objects.Where(o => vm.Scene.InPrimary(o)).Any(o =>
            (o.TextPlayback?.VisibleText ?? o.Get(PropertyType.PR_TEXT).AsString()).Contains(Text, StringComparison.Ordinal))) return false;
        return Variables.All(v => v.Matches(vm));
    }
}

/// <summary>Read-only variable observation, without evaluating script expressions or calling functions.</summary>
public sealed record RouteVariable
{
    public string Name { get; set; } = "";
    public int[] Indices { get; set; } = [];
    public string? Value { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
    public string Key => Name + (Indices.Length == 0 ? "" : "[" + string.Join(",", Indices) + "]");
    public LmValue? Read(LmVm vm)
    {
        var variable = vm.Expressions.Variables.Find(Name)?.Variable;
        if (variable is null) return null;
        if (Indices.Length == 0) return variable.Get();
        if (Indices.Length != variable.Dimensions.Count || Indices.Where((n, i) => n < 0 || n >= variable.Dimensions[i]).Any()) return null;
        return variable.Get(variable.Offset(Indices));
    }
    public bool Matches(LmVm vm) => Read(vm) is { } value && (Value is null || value.AsString() == Value) &&
        (Min is null || value.AsFloat() >= Min) && (Max is null || value.AsFloat() <= Max);
}

public sealed record RouteEvent(string Id, string Action, long Instructions, long TimeMs, string? Menu, string? Choice,
    string[] Available, string[] Stack, Dictionary<string, string?> Watches, int? Slot);
public sealed record RouteResult(string Name, uint Seed, bool Completed, int NextStep, string? Failure, RouteEvent[] Events);

/// <summary>Deterministic headless player operations. Never assigns variables or changes the execution stack.</summary>
public sealed class PlayRouteRunner
{
    private readonly PlayRoute route;
    private readonly List<RouteEvent> events = [];
    private long? stepStarted;
    private RouteStep? pending;
    private RouteEvent? pendingEvent;
    private int phase;
    private readonly List<RouteStep> checkpoints = [];
    public int NextStep { get; private set; }
    public bool Completed => NextStep == route.Steps.Length;
    public string? Failure { get; private set; }
    public bool Finished => Completed || Failure is not null;
    public PlayRouteRunner(PlayRoute route) { this.route = route; }
    public RouteResult Result => new(route.Name, route.Seed, Completed, NextStep, Failure, events.ToArray());
    public void Observe(LmVm vm)
    {
        foreach (var step in checkpoints)
            if (!vm.SaveGame(step.Slot!.Value, route.Name + ":" + step.Id)) Fail("Checkpoint rejected: " + step.Id);
        checkpoints.Clear();
        if (Finished) return;
        stepStarted ??= vm.Now;
        var current = route.Steps[NextStep];
        if (vm.Now - stepStarted >= (current.TimeoutMs ?? route.StepTimeoutMs)) { Fail("Timed out: " + current.Id); return; }
        if (current.Action is "wait" or "stop" && current.When!.Matches(vm))
        {
            Complete(vm, current, null, null, []);
            foreach (var step in checkpoints)
                if (!vm.SaveGame(step.Slot!.Value, route.Name + ":" + step.Id)) Fail("Checkpoint rejected: " + step.Id);
            checkpoints.Clear();
        }
    }
    public void Input(LmVm vm)
    {
        if (Finished) return;
        var step = route.Steps[NextStep];
        if (step.Action is "text" or "button" or "key" && (step.When?.Matches(vm) ?? true))
        {
            if (step.Action == "text")
            {
                if (vm.Scene.Find(step.Target!) is not { Kind: SceneObjectKind.Edit } edit || !vm.IsInputAvailable(edit) || !vm.FocusControl(edit.Name)) return;
                vm.CommitEditText(step.Text!); Complete(vm, step, null, null, []); return;
            }
            if (step.Action == "key")
            {
                if (phase++ == 0) { vm.Input.KeysDown.Add(step.Key!.Value); vm.Input.KeysClicked.Add(step.Key.Value); return; }
                vm.Input.KeysDown.Remove(step.Key!.Value); Complete(vm, step, null, null, []); return;
            }
            if (vm.Scene.Find(step.Target!) is not { Kind: SceneObjectKind.Button } button || !vm.IsInputAvailable(button)) return;
            if (phase++ == 0) { vm.PressControl(button); vm.QueueObjectEvent(button, PropertyType.PR_ONLBTNDOWN); return; }
            vm.ReleaseControl(button); vm.QueueObjectEvent(button, PropertyType.PR_ONLBTNUP);
            if (vm.ActivateButton(button)) Complete(vm, step, null, null, []);
            return;
        }
        pending = null; pendingEvent = null;
        vm.Diagnostics.Trace += Accepted;
        try { vm.AutoInput(Choose); }
        finally { vm.Diagnostics.Trace -= Accepted; }
        int Choose(SceneObject menu, IReadOnlyList<MenuItem> items)
        {
            // A menu can already be on the front surface while the opening Flip is suspended.
            if (step.Action is "wait" or "stop" && step.When is { WaitPc: not null } waiting && waiting.Component == menu.Name) return -1;
            var candidates = new[] { step }.Concat(route.Rules);
            foreach (var candidate in candidates)
            {
                if (candidate.Action != "select" || !(candidate.When?.Matches(vm, menu, items) ?? true)) continue;
                int index = candidate.Index ?? Enumerable.Range(0, items.Count).FirstOrDefault(i => candidate.Pattern
                    ? PlayRoute.Match(candidate.Select!, items[i].Name) : candidate.Select == items[i].Name, -1);
                if (index < 0 || index >= items.Count) continue;
                if (candidate.BeforeSelect && !vm.SaveGame(candidate.Slot!.Value, route.Name + ":" + candidate.Id))
                { Fail("Checkpoint rejected: " + candidate.Id); return -1; }
                pending = candidate; pendingEvent = Event(vm, candidate, menu.Name, items[index].Name, items.Select(i => i.Name).ToArray());
                return index;
            }
            if (route.DefaultChoice is { } fallback && fallback < items.Count)
            {
                pendingEvent = Event(vm, new() { Id = "default-choice" }, menu.Name, items[fallback].Name, items.Select(i => i.Name).ToArray());
                return fallback;
            }
            Fail($"Unmatched menu at step {step.Id}: {menu.Name} source={menu.Get(PropertyType.PR_SOURCE).AsString()} choices=[{string.Join(" | ", items.Select(i => i.Name))}] stack={string.Join(" > ", vm.GetExecutionStack().Select(f => f.Script + "@" + f.NextInstruction))}");
            events.Add(Event(vm, step with { Action = "unmatched" }, menu.Name, null, items.Select(i => i.Name).ToArray()));
            return -1;
        }
        void Accepted(VmTraceEntry entry)
        {
            if (entry.Kind != "choice" || pendingEvent is null) return;
            events.Add(pendingEvent);
            if (ReferenceEquals(pending, step)) Advance(step);
        }
    }
    private RouteEvent Event(LmVm vm, RouteStep step, string? menu, string? choice, string[] available) =>
        new(step.Id, step.Action, vm.InstructionCount, vm.Now, menu, choice, available,
            vm.GetExecutionStack().Select(f => f.Script + "@" + f.NextInstruction.ToString(CultureInfo.InvariantCulture)).ToArray(),
            route.Watches.ToDictionary(w => w.Key, w => w.Read(vm)?.AsString(), StringComparer.Ordinal), step.Slot);
    private void Complete(LmVm vm, RouteStep step, string? menu, string? choice, string[] available)
    { events.Add(Event(vm, step, menu, choice, available)); Advance(step); }
    private void Advance(RouteStep step)
    { if (step.Slot is not null && !step.BeforeSelect) checkpoints.Add(step); NextStep++; phase = 0; stepStarted = null; }
    public void Fail(string reason) { Failure ??= reason; }
    public void WriteReport(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var json = new RouteJson(new JsonSerializerOptions(RouteJson.Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        File.WriteAllText(path, JsonSerializer.Serialize(Result, json.RouteResult));
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(PlayRoute))]
[JsonSerializable(typeof(RouteResult))]
internal partial class RouteJson : JsonSerializerContext;
