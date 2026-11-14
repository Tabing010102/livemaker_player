using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveMaker.Player.Automation;

public sealed record ScenarioDocument
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "scenario";
    public long TimeoutMs { get; set; } = 600000;
    public long StepTimeoutMs { get; set; } = 20000;
    public bool CapturePages { get; set; }
    /// <summary>The suite generates this checkpoint by replaying player operations before launching the renderer.</summary>
    public string? PrepareRoute { get; set; }
    public string? PrepareUntil { get; set; }
    public string? PrepareVariant { get; set; }
    public List<ScenarioStep> Steps { get; set; } = [];
    /// <summary>The suite starts each phase in a fresh process, sharing this scenario's save directory.</summary>
    public List<ScenarioDocument> Restarts { get; set; } = [];
    public static ScenarioDocument Load(string path) => Parse(File.ReadAllText(path));
    public static ScenarioDocument Parse(string json)
    {
        var document = JsonSerializer.Deserialize(json, ScenarioJson.Default.ScenarioDocument) ?? throw new InvalidDataException("Empty scenario.");
        document.Validate(); return document;
    }
    public void Validate()
    {
        if (Version != 1 || TimeoutMs <= 0 || StepTimeoutMs <= 0 || Steps.Count == 0) throw new InvalidDataException("Scenario requires version 1, positive timeouts, and steps.");
        if (PrepareVariant is not (null or "true" or "corrupt" or "sacrifice") || PrepareVariant is not null && PrepareRoute is null)
            throw new InvalidDataException("Invalid prepared route variant.");
        foreach (var step in Steps)
        {
            if (step.TimeoutMs <= 0 || step.Ms < 0 || step.Page < 0 || step.Slot < 0 || step.SavedState < 0 || step.MinHistory < 0 || step.MinRead < 0 || step.Index < 0 || step.IntervalMs <= 0 || step.Fraction is < 0 or > 1 || step.TextFraction is < 0 or > 1)
                throw new InvalidDataException("Invalid scenario number.");
            if (step.Button is not ("left" or "right")) throw new InvalidDataException("button must be left/right.");
            bool condition = step.Ms is not null || step.Page is not null || step.Text is not null || step.Target is not null || step.Targets.Count > 0 || step.Component is not null || step.Menu || step.Slot is not null || step.SavedState is not null || step.MinHistory is not null || step.MinRead is not null;
            bool position = step.Target is not null || step.X is not null && step.Y is not null;
            bool valid = step.Action switch
            {
                "wait" or "advance" or "assert" => condition,
                "click" or "move" => position,
                "key" => step.Key is not null && ScenarioKeys.TryGet(step.Key, out _),
                "text" => step.Text is not null,
                "capture" => !string.IsNullOrWhiteSpace(step.Name) && step.Name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && step.Name is not ("." or ".."),
                "save" => step.Slot is not null && !string.IsNullOrEmpty(step.Caption),
                "load" => step.Slot is not null,
                "drag" => step.Target is not null && step.Fraction is not null,
                _ => false
            };
            if (!valid) throw new InvalidDataException($"Invalid scenario action or arguments: {step.Action}");
            if (step.Property is not null && (step.Component is null || step.Value is null)) throw new InvalidDataException("property requires component and value.");
            if (step.TextState is not null && (step.Component is null || step.TextState is not ("revealing" or "complete"))) throw new InvalidDataException("textState requires component and revealing/complete.");
            if (step.TextFraction is not null && step.TextState != "revealing") throw new InvalidDataException("textFraction requires revealing textState.");
        }
        foreach (var restart in Restarts)
        {
            if (restart.Restarts.Count > 0) throw new InvalidDataException("Restart phases cannot have nested restarts.");
            restart.Validate();
        }
    }
}
public sealed record ScenarioStep
{
    public string Action { get; set; } = "";
    public string? Name { get; set; }
    public long? TimeoutMs { get; set; }
    public string? Target { get; set; }
    public List<string> Targets { get; set; } = [];
    public bool Prefix { get; set; }
    public int? Index { get; set; }
    public float? X { get; set; }
    public float? Y { get; set; }
    public string Button { get; set; } = "left";
    public string? Key { get; set; }
    public string? Text { get; set; }
    public long? Page { get; set; }
    public long? Ms { get; set; }
    public string? Component { get; set; }
    public bool Visible { get; set; } = true;
    public bool? InputAvailable { get; set; }
    public string? TextState { get; set; }
    public double? TextFraction { get; set; }
    public int? SavedState { get; set; }
    public int? MinHistory { get; set; }
    public int? MinRead { get; set; }
    public string? Property { get; set; }
    public string? Value { get; set; }
    public bool Menu { get; set; }
    public int? Slot { get; set; }
    public string? Caption { get; set; }
    public float? Fraction { get; set; }
    public int IntervalMs { get; set; } = 160;
}
public sealed record ScenarioTarget(string Component, string Kind, string Name, int Index, bool Enabled, float X, float Y, float Width, float Height);
public sealed record ScenarioMenuItem(string Name, bool Enabled, bool Visible, bool Selected, bool Active, bool Settled, bool Leaving,
    string Source, string AnimationSource, int AnimationFrame, string NormalSource, string DisabledSource);
public sealed record ScenarioControl(string Name, string Phase, bool InputAvailable, int ActiveIndex, string Source, IReadOnlyList<ScenarioMenuItem> Items);
public sealed record ScenarioSnapshot(long TimeMs, long Pages, string Location, string Text, IReadOnlyList<ScenarioTarget> Targets)
{
    public IReadOnlyList<ScenarioControl> Controls { get; init; } = [];
    public IReadOnlyList<ScenarioMessage> Messages { get; init; } = [];
    public int HistoryCount { get; init; }
    public int ReadCount { get; init; }
}
public sealed record ScenarioMessage(string Name, string Script, int Command, int Page, string Text, bool DisplayOnly, bool Boundary, bool Playing, bool Paused);
public sealed record ScenarioHistory(string Group, string Text, string Script, int Command, int Page);
public sealed record ScenarioSavedState(IReadOnlyList<ScenarioMessage> Messages, IReadOnlyList<ScenarioHistory> History, IReadOnlyList<LiveMaker.Core.Vm.VmReadMark> ReadMarks);
public sealed record ScenarioStepResult(int Index, string Action, string? Name, string Status, long TimeMs, string? Detail, ScenarioSnapshot? Snapshot);
public sealed record ScenarioReport(string Name, string Status, long TimeMs, IReadOnlyList<ScenarioStepResult> Steps);

public interface IScenarioHost
{
    long Now { get; }
    void BeginStep();
    bool Matches(ScenarioStep step, long elapsed);
    bool Perform(ScenarioStep step);
    void Advance();
    void Capture(string name);
    ScenarioSnapshot Snapshot();
}

/// <summary>Bounded, fail-fast scheduler. Unreached steps are reported as blocked, never successful.</summary>
public sealed class ScenarioRunner
{
    private readonly ScenarioDocument document;
    private readonly List<ScenarioStepResult> results = [];
    private int index;
    private long? stepStart, start;
    private long nextAdvance;
    public bool Finished { get; private set; }
    public bool Passed => Finished && index == document.Steps.Count;
    public ScenarioRunner(ScenarioDocument document) { document.Validate(); this.document = document; }
    public void Update(IScenarioHost host)
    {
        if (Finished) return;
        start ??= host.Now;
        if (stepStart is null) { stepStart = host.Now; host.BeginStep(); }
        var step = document.Steps[index];
        long elapsed = host.Now - stepStart.Value;
        try
        {
            if (host.Now - start >= document.TimeoutMs || elapsed >= (step.TimeoutMs ?? document.StepTimeoutMs))
            { Fail(host, "Timed out waiting for this step."); return; }
            bool completed;
            if (step.Action is "wait" or "advance" or "assert")
            {
                completed = host.Matches(step, elapsed);
                if (!completed && step.Action == "assert") { Fail(host, "Assertion did not match."); return; }
                if (!completed && step.Action == "advance" && host.Now >= nextAdvance)
                { host.Advance(); nextAdvance = host.Now + step.IntervalMs; }
            }
            else completed = host.Perform(step);
            if (!completed) return;
            results.Add(new(index, step.Action, step.Name ?? step.Target, "passed", host.Now, null, host.Snapshot()));
            index++; stepStart = null;
            Finished = index == document.Steps.Count;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        { Fail(host, ex.Message); }
    }
    public void Fail(IScenarioHost host, string reason)
    {
        if (Finished) return;
        var step = document.Steps[index];
        host.Capture("failure");
        results.Add(new(index, step.Action, step.Name ?? step.Target, "failed", host.Now, reason, host.Snapshot()));
        for (int i = index + 1; i < document.Steps.Count; i++)
            results.Add(new(i, document.Steps[i].Action, document.Steps[i].Name ?? document.Steps[i].Target, "blocked", host.Now, "Previous step failed.", null));
        Finished = true;
    }
    public ScenarioReport Report(long now) => new(document.Name, Passed ? "passed" : Finished ? "failed" : "incomplete", now, results.ToArray());
}

public static class ScenarioKeys
{
    public static bool TryGet(string key, out int[] keys)
    {
        var result = new List<int>();
        foreach (string part in key.Split('+'))
        {
            int code = part.ToUpperInvariant() switch
            {
                "ENTER" => 257, "ESCAPE" or "ESC" => 256, "SPACE" => 32, "TAB" => 258, "BACKSPACE" => 259,
                "DELETE" => 261, "LEFT" => 263, "RIGHT" => 262, "UP" => 265, "DOWN" => 264,
                "HOME" => 268, "END" => 269, "PAGEUP" => 266, "PAGEDOWN" => 267,
                "CTRL" => 341, "SHIFT" => 340, "ALT" => 342,
                "F6" => 295, "F7" => 296, "F8" => 297, "F9" => 298, "F10" => 299, "F11" => 300,
                "PLUS" => 61, "MINUS" => 45,
                _ => part.Length == 1 && char.IsAsciiLetterOrDigit(part[0]) ? char.ToUpperInvariant(part[0]) : -1
            };
            if (code < 0) { keys = []; return false; } result.Add(code);
        }
        keys = result.ToArray(); return keys.Length > 0;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, UseStringEnumConverter = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ScenarioDocument))]
[JsonSerializable(typeof(GameRunResult))]
[JsonSerializable(typeof(ScenarioSavedState))]
internal partial class ScenarioJson : JsonSerializerContext;

public static class PlayerReports
{
    private static readonly ScenarioJson Context = new(new JsonSerializerOptions(ScenarioJson.Default.Options)
    { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    public static string Serialize(GameRunResult result) => JsonSerializer.Serialize(result, Context.GameRunResult);
    public static void Write(string path, GameRunResult result)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, Serialize(result));
    }
}
