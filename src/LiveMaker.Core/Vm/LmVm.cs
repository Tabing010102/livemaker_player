using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Vm;

/// <summary>Single-threaded, deterministic VM. All times are milliseconds supplied by the host.</summary>
public sealed partial class LmVm : IDisposable
{
    private sealed class Frame(string path, LsbScript script, int pc, IReadOnlyList<string> parameters, string sender, string result, string? eventKey, bool isEvent)
    {
        public string Path { get; set; } = path;
        public LsbScript Script { get; set; } = script;
        public int Pc { get; set; } = pc;
        public LmVariable Parameters { get; } = MakeParameters(parameters);
        public string Sender { get; } = sender;
        public string ResultVariable { get; } = result;
        public LmVariable ResultValues { get; private set; } = new(OperandType.String);
        public LmValue Result
        {
            get => ResultValues.Get();
            set
            {
                if (!ResultValues.IsArray && ResultValues.Type != value.Type) ResultValues = new(value.Type);
                ResultValues.SetScalar(value);
            }
        }
        public string? EventKey { get; } = eventKey;
        public bool IsEvent { get; } = isEvent;
        public SceneObject? PreparingMenu { get; set; }
        public bool IsAfterLoad { get; set; }
        public Dictionary<uint, bool> Branches { get; } = [];
        public WaitState? Wait { get; set; }
        private static LmVariable MakeParameters(IReadOnlyList<string> parameters) { var value = new LmVariable(OperandType.String); value.Replace(parameters.Select(LmValue.From)); return value; }
    }
    private sealed record WaitState(Func<bool> ContinueWaiting, long? Deadline, bool StopEvents, CommandType Kind = CommandType.Wait, string Target = "",
        SceneObject? Owner = null, TextPlayback? Playback = null, bool? Detached = null);
    private sealed record QueuedEvent(string Script, string Sender, PropertyType Kind, IReadOnlyList<string> Parameters, string? Key, ScriptLocation? Origin);
    private readonly IScriptSource scripts;
    private readonly List<Frame> frames = [];
    private readonly Queue<QueuedEvent> events = new();
    private readonly HashSet<string> activeEvents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LmValue> systemValues = new(StringComparer.OrdinalIgnoreCase);
    private long mediaRevision = long.MinValue;
    private long translationRevision = long.MinValue;
    private Frame? Current => frames.LastOrDefault();
    public LmVm(IScriptSource scripts, VmOptions? options = null, LmEncoding? encoding = null,
        ITextMeasurer? textMeasurer = null, IAudioHost? audio = null, IScreenCapture? screenCapture = null, ISystemHost? system = null, IVideoHost? video = null)
    {
        this.scripts = scripts; Options = options ?? new(); Expressions = new(encoding);
        if (Options.CollectCoverage) { Coverage = new(); Expressions.Evaluator.FunctionInvoked = Coverage.Function; }
        Expressions.SystemResolver = ResolveSystem; Expressions.HostFunction = InvokeHostFunction;
        Expressions.ReportUnimplemented = ReportUnimplemented; Expressions.Functions.RandomState = Options.RandomSeed;
        TextMeasurer = textMeasurer ?? new HeadlessTextMeasurer(); Audio = audio ?? new HeadlessAudioHost();
        Video = video ?? new NullVideoHost();
        ScreenCapture = screenCapture ?? new HeadlessScreenCapture(); SystemHost = system ?? new HeadlessSystemHost();
        Scene.Removed += item => { mediaStops.Remove(item.Name); MediaHost(item).Stop(item.Name); StopCinemaSounds(item); StopControlAnimations(item); StopPreviewSounds(item.PreviewSelection); ClearText(item); };
        Scene.Removed += UnbindPreviewChildren;
        Scene.Reparented += item =>
        {
            RefreshCinemaPause(item);
            foreach (var nested in Scene.DrawOrder(item.Name)) RefreshCinemaPause(nested);
        };
        systemValues["@SoundON"] = true; systemValues["@TextDelay"] = 50;
        systemValues["@SelIndex"] = -1; systemValues["@SelStr"] = ""; systemValues["@HistoryMaxCount"] = 100;
    }
    public VmOptions Options { get; }
    public ExpressionRuntime Expressions { get; }
    public SceneGraph Scene { get; } = new();
    public VmDiagnostics Diagnostics { get; } = new();
    public VmCoverage? Coverage { get; }
    public VmInput Input { get; } = new();
    public ITextMeasurer TextMeasurer { get; }
    public IAudioHost Audio { get; }
    public IScreenCapture ScreenCapture { get; }
    public ISystemHost SystemHost { get; }
    public GameFileSystem? Files { get => Expressions.Files; set => Expressions.Files = value; }
    private GameFileSystem.ReadBatch? updateReads;
    private GameFileSystem.ReadBatch? ResourceReads => updateReads?.BelongsTo(Files) == true ? updateReads : null;
    public Func<string, MediaFrameInfo?>? MediaFrameInfoProvider { get; set; }
    private void CheckMediaRevisions()
    {
        if (Files is not { } files) return;
        if (mediaRevision == files.MediaRevision && translationRevision == files.TranslationRevision) return;
        imageSizes.Clear(); controlFrameDurations.Clear();
        mediaRevision = files.MediaRevision; translationRevision = files.TranslationRevision;
    }
    public LpbProject? Project { get; private set; }
    public int Width { get; private set; } = 800;
    public int Height { get; private set; } = 600;
    public long Now { get; private set; }
    public long InstructionCount { get; private set; }
    public long PageCount { get; private set; }
    public int HistoryCount => GetHistoryCount("");
    public int StackDepth => frames.Count == 0 ? 0 : frames.Count - 1 + (frames[0].IsEvent ? 1 : 0);
    public int PendingEventCount => events.Count;
    public VmState State { get; private set; } = VmState.Ready;
    public ScriptLocation? Location { get; private set; }
    public bool InstructionBudgetExhausted { get; private set; }
    public VmFrameStatus[] GetExecutionStack() => frames.Select(f => new VmFrameStatus(f.Path, f.Pc,
        f.Wait?.Kind.ToString(), f.Wait?.Target, f.Wait?.Deadline, f.IsEvent,
        f.Wait is not null && f.Pc > 0 && f.Script.Commands[f.Pc - 1].Arguments.GetValueOrDefault("Calc") is LiveParser condition ? condition.Render() : null,
        f.Parameters.Values.Select(v => v.AsString()).ToArray())).ToArray();
    public void LoadProject(LpbProject project)
    {
        Project = project; Width = project.Width; Height = project.Height;
        foreach (var setting in project.SystemSettings)
            Expressions.Variables.Declare(setting.Name.Text, setting.Value.Type, VariableScope.Status, () => LmValue.FromOperand(setting.Value));
    }
    public void Start(string script, IReadOnlyList<string>? parameters = null)
    {
        frames.Clear(); events.Clear(); activeEvents.Clear();
        Push(script, 0, parameters ?? [], "", "", null); State = VmState.Running;
    }
    public static LmVm FromGame(GameFileSystem files, VmOptions? options = null, LmEncoding? encoding = null)
    {
        encoding ??= new();
        var vm = new LmVm(new VfsScriptSource(files, encoding), options, encoding) { Files = files };
        if (files.SaveDirectory is not null) vm.AttachSaves(new(encoding, files.SaveDirectory, files.GameDirectory));
        if (VmProjectLoader.Load(files, encoding) is { } project) { vm.LoadProject(project); vm.Start(project.InitialScript.Text); }
        else vm.Start("ゲームメイン.lsb");
        return vm;
    }
    public void Update(long now, int? instructionBudget = null) => Update(now, instructionBudget, null);
    internal void Update(long now, int? instructionBudget, GameFileSystem.ReadBatch? frameReads)
    {
        if (now < Now) throw new ArgumentOutOfRangeException(nameof(now), "VM time must be monotonic.");
        var deltaMs = now - Now;
        Now = now; InstructionBudgetExhausted = false;
        if (State is VmState.Faulted or VmState.Terminated or VmState.Ready) return;
        using var ownedReads = frameReads is null ? Files?.BeginReadBatch() : null;
        var previous = updateReads;
        updateReads = frameReads ?? ownedReads;
        try
        {
            if (Coverage is not null) Coverage.Updates++;
            Audio.Update(now);
            Video.Update(now);
            UpdateControlInput();
            UpdateObjects();
            UpdatePropertyMotions(deltaMs);
            var remaining = instructionBudget ?? Options.InstructionsPerUpdate;
            if (remaining < 1) throw new ArgumentOutOfRangeException(nameof(instructionBudget));
            var permitDispatch = Current?.Wait is not null || !frames.Any(f => f.IsEvent);
            while (remaining > 0)
            {
                Expressions.Variables.Depth = StackDepth;
                if (permitDispatch && Current?.Wait?.StopEvents != true && events.Count > 0)
                {
                    DispatchNext(); permitDispatch = false; continue;
                }
                if (Current is not { } frame) { State = VmState.Completed; break; }
                if (frame.Wait is { } wait)
                {
                    if ((wait.Deadline is null || now < wait.Deadline) && wait.ContinueWaiting())
                    {
                        if (frame.Pc > 0 && frame.Pc <= frame.Script.Commands.Count) Coverage?.Wait(new(frame.Path, frame.Pc - 1, frame.Script.Commands[frame.Pc - 1].LineNumber));
                        State = VmState.Waiting; break;
                    }
                    frame.Wait = null;
                }
                if ((uint)frame.Pc >= frame.Script.Commands.Count)
                {
                    Return(); permitDispatch = Current?.Wait is not null || !frames.Any(f => f.IsEvent); continue;
                }
                var pc = frame.Pc++; var command = frame.Script.Commands[pc];
                Location = new(frame.Path, pc, command.LineNumber);
                InstructionCount++; remaining--;
                if (Options.TraceInstructions) Diagnostics.Emit(new(Now, "cmd", command.Type.ToString(), Location));
                if (command.Mute != 0) continue;
                Coverage?.Command(Location, command.Type);
                State = VmState.Running; Execute(frame, command);
                if (State is VmState.Terminated or VmState.Faulted) break;
                // Exit can pop an event before its end-of-script path. Drain the remaining
                // events against this input snapshot before resuming the root wait.
                if (!frames.Contains(frame)) permitDispatch = Current?.Wait is not null || !frames.Any(f => f.IsEvent);
                if (frame.Wait is not null)
                {
                    // A deliberate wait (also in a callee) presents work done by the opening script.
                    // An instruction-budget split before that point must not present a half-positioned menu.
                    foreach (var pending in frames) FinishMenuPreparation(pending);
                    State = VmState.Waiting; break;
                }
                if (!ContinuesWithoutUpdate(command) && !frame.IsEvent && !frames.Any(f => f.IsEvent)) break;
            }
            if (remaining == 0)
            {
                InstructionBudgetExhausted = true;
                if (instructionBudget is null || instructionBudget >= Options.InstructionsPerUpdate)
                    Diagnostics.Emit(new(Now, "suspected-loop", "Instruction budget exhausted without yielding.", Location));
            }
            // Native save/load requests are committed after the scheduler returns, not inside
            // an event command. A diagnostic instruction budget is not a natural yield point.
            if (!InstructionBudgetExhausted && State != VmState.Faulted) CommitSaveRequest();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ExpressionEvaluationException or FormatException or ArithmeticException or InvalidOperationException or ArgumentException)
        {
            State = VmState.Faulted;
            var error = new VmTraceEntry(Now, "exception", ex.Message, Location); Diagnostics.Errors.Add(error); Diagnostics.Emit(error);
        }
        finally { updateReads = previous; Input.ClearEdges(); }
    }
    // TComWhileInit/WhileLoop override GetNotUpdate with a constant true (18EFE4),
    // even when their serialized flag is zero. Yielding here adds one frame per iteration.
    private static bool ContinuesWithoutUpdate(LsbCommand command) => command.NotUpdate != 0 || command.Type is CommandType.WhileInit or CommandType.WhileLoop;
    private void Push(string reference, uint numericLabel, IReadOnlyList<string> parameters, string sender, string result, string? eventKey, bool isEvent = false)
    {
        if (frames.Count >= Options.MaximumStackDepth) throw new ExpressionEvaluationException("Call stack limit exceeded.");
        var (path, script, pc) = Target(reference, numericLabel);
        frames.Add(new(path, script, pc, parameters, sender, result, eventKey, isEvent)); Expressions.Variables.Depth = StackDepth;
    }
    private (string Path, LsbScript Script, int Pc) Target(string reference, uint numericLabel)
    {
        if (reference.StartsWith(':')) reference = (Current?.Path ?? "") + reference;
        if (reference.Length == 0) reference = Current?.Path ?? throw new InvalidDataException("Missing script target.");
        var parsed = GamePath.ParseReference(reference); var script = scripts.Load(parsed.Path);
        var pc = checked((int)numericLabel);
        if (parsed.Label is not null)
        {
            pc = script.Commands.FindIndex(c => c.Type == CommandType.Label && string.Equals(c.Get<LsbString>("Name").Text, parsed.Label, StringComparison.OrdinalIgnoreCase));
            if (pc < 0) throw new InvalidDataException($"Label '{parsed.Label}' not found in {parsed.Path}.");
        }
        if (pc > script.Commands.Count) throw new InvalidDataException("Script target index out of range.");
        return (parsed.Path, script, pc);
    }
    private void Return()
    {
        var frame = Current!; var depth = StackDepth;
        if (depth > 0) Expressions.Variables.ReturnFrom(depth);
        frames.RemoveAt(frames.Count - 1); Expressions.Variables.Depth = StackDepth;
        if (frame.EventKey is not null) activeEvents.Remove(frame.EventKey);
        FinishMenuPreparation(frame);
        if (frame.ResultVariable.Length != 0 && Current is not null)
        {
            if (frame.ResultValues.IsArray && !frame.ResultVariable.Contains('[', StringComparison.Ordinal) && Expressions.Resolve(frame.ResultVariable)?.Variable is { } target)
            {
                target.Replace(frame.ResultValues.Values);
                if (frame.ResultValues.Dimensions.Count > 1) target.Resize(frame.ResultValues.Dimensions.ToArray());
            }
            else SetVariable(frame.ResultVariable, frame.Result);
        }
    }
    private void SetVariable(string name, LmValue value)
    {
        var reference = Expressions.Resolve(name);
        if (reference is not null) reference.Set(value);
        else if (name.Contains('[', StringComparison.Ordinal)) Expressions.Evaluator.Evaluate(name + " = \"" + value.AsString().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"");
        else throw new ExpressionEvaluationException($"Unknown result variable '{name}'.");
    }
    public void ReportUnimplemented(string kind, string name) => Diagnostics.Missing(Now, kind, name, Location);
    public void QueueObjectEvent(SceneObject sender, PropertyType kind, IReadOnlyList<string>? parameters = null)
    {
        var script = sender.Get(kind).AsString(); if (script.Length == 0) return;
        if (kind is PropertyType.PR_ONLBTNDOWN or PropertyType.PR_ONLBTNUP)
        {
            if (sender.Kind == SceneObjectKind.Button) return;
            if (parameters is null)
            {
                var (x, y) = Scene.Position(sender);
                parameters = [(Input.MouseX - x).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    (Input.MouseY - y).ToString(System.Globalization.CultureInfo.InvariantCulture)];
            }
        }
        // Preview selection guards ONSELECT, but queues an ONPLAYEND for each completed choice,
        // even if a previous completion handler is still waiting (139B78 vs 139D3D).
        var key = (sender.Kind, kind) is (SceneObjectKind.Message, PropertyType.PR_ONNOTIFY)
            or (SceneObjectKind.PreviewMenu, PropertyType.PR_ONPLAYEND) ? null : sender.Name + ":" + kind;
        if (key is not null && !activeEvents.Add(key)) return;
        events.Enqueue(new(script, sender.Name, kind, parameters ?? [], key, sender.TextPlayback?.Origin ?? sender.Origin ?? Location));
    }
    private void DispatchNext()
    {
        var evt = events.Dequeue();
        if (evt.Kind == PropertyType.PR_ONIDLE && Scene.Find(evt.Sender)?.Get(PropertyType.PR_ONIDLE).AsString() != evt.Script)
        { if (evt.Key is not null) activeEvents.Remove(evt.Key); return; }
        Diagnostics.Emit(new(Now, "dispatch", evt.Kind + (evt.Parameters.Count > 0 ? ":" + evt.Parameters[0] : ""), evt.Origin, evt.Sender));
        Coverage?.Dispatch(evt.Kind, evt.Parameters);
        Push(evt.Script, 0, evt.Parameters, evt.Sender, "", evt.Key, true);
        if (evt.Kind == PropertyType.PR_ONOPENING) Current!.PreparingMenu = Scene.Find(evt.Sender);
    }
    internal void DispatchTextBatch(SceneObject owner, IReadOnlyList<EventGlyph> batch, ScriptLocation origin)
    {
        Diagnostics.Emit(new(Now, "batch", string.Join(",", batch.Select(e => e.Name + (e.EndBatch ? "(END)" : ""))), origin, owner.Name));
        foreach (var evt in batch)
        {
            if (evt.Payload.Text.Length == 0) continue;
            if (owner.Get(PropertyType.PR_ONNOTIFY).AsString().Length != 0) QueueObjectEvent(owner, PropertyType.PR_ONNOTIFY, evt.Parameters);
            else
            {
                Coverage?.FallbackEvent(evt.Name);
                if (evt.Name == "PAUSE") owner.Set(PropertyType.PR_TEXTPAUSED, true);
                else ReportUnimplemented("event", evt.Name);
            }
        }
    }
    internal void ReportPage(SceneObject owner, TextPlayback playback)
    {
        if (playback.VisibleText.Length == 0) return;
        PageCount++;
        Coverage?.Page(playback);
        if (currentRead is not null && readMessageBox.Equals(owner.Name, StringComparison.OrdinalIgnoreCase))
        { readMarks.Add(currentRead); currentRead = null; readMessageBox = ""; }
        if (playback.RecordHistory) RecordHistory(owner, playback);
        Diagnostics.Emit(new(Now, "page", playback.VisibleText, playback.Origin, owner.Name, playback.PageIndex));
    }
    internal void StartTextPage(SceneObject owner, int index)
    {
        if (owner.TextPlayback is not { DisplayOnly: false } text || (uint)index >= text.PageCount) return;
        text.SetPage(index, Now);
        currentRead = new(text.Origin.Script, text.Origin.Instruction, index); readMessageBox = owner.Name;
        QueueObjectEvent(owner, PropertyType.PR_ONPLAYSTART, [readMarks.Contains(currentRead) ? "1" : "0"]);
    }
    private void ClearText(SceneObject owner)
    {
        owner.TextPlayback?.Finish();
        if (readMessageBox.Equals(owner.Name, StringComparison.OrdinalIgnoreCase)) { currentRead = null; readMessageBox = ""; }
    }
}
