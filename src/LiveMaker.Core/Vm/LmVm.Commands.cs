using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed record FlipState(int Wipe, long StartMs, long DurationMs, bool Reverse, IReadOnlyList<string> Targets)
{
    public int Parameter0 { get; init; }
    public int Parameter1 { get; init; }
    public string Source { get; init; } = "";
    public bool DifferenceOnly { get; init; }
    public double Progress(long now) => DurationMs <= 0 ? 1 : Math.Clamp((now - StartMs) / (double)DurationMs, 0, 1);
}

public sealed partial class LmVm
{
    public FlipState? Flip { get; private set; }
    /// <summary>The renderer may freeze the logical front before Flip moves or deletes its objects.</summary>
    public event Action? BeforeAnimatedFlip;
    private LmValue Evaluate(LsbCommand command, string field, LmValue? fallback = null) => command.Arguments.TryGetValue(field, out var value)
        && value is LiveParser { Operations.Count: > 0 } expression ? Expressions.Evaluator.Evaluate(expression) : fallback ?? LmValue.Zero;
    private void Execute(Frame frame, LsbCommand command)
    {
        bool Condition() => Evaluate(command, "Calc", LmValue.From(true)).AsBool();
        switch (command.Type)
        {
            case CommandType.Comment: case CommandType.Label:
            case CommandType.IFDEF: case CommandType.IFNDEF: case CommandType.ENDIF: return;
            case CommandType.Calc: case CommandType.WhileInit: Evaluate(command, "Calc"); return;
            case CommandType.VarNew:
                var type = (OperandType)command.Get<byte>("Type");
                Expressions.Variables.Declare(command.Get<LsbString>("Name").Text, type, (VariableScope)command.Get<byte>("Scope"),
                    () => Evaluate(command, "InitVal", LmValue.Default(type))); return;
            case CommandType.VarDel: Expressions.Variables.Delete(command.Get<LsbString>("Name").Text); return;
            case CommandType.If:
                frame.Branches[command.Indent] = Condition();
                if (!frame.Branches[command.Indent]) frame.Pc = NextSibling(frame, frame.Pc, command.Indent);
                return;
            case CommandType.Elseif: case CommandType.Else:
                if (frame.Branches.GetValueOrDefault(command.Indent))
                {
                    do { frame.Pc = NextSibling(frame, frame.Pc, command.Indent); }
                    while (frame.Pc < frame.Script.Commands.Count && frame.Script.Commands[frame.Pc].Indent == command.Indent
                        && frame.Script.Commands[frame.Pc].Type is CommandType.Else or CommandType.Elseif && ++frame.Pc > 0);
                }
                else
                {
                    frame.Branches[command.Indent] = command.Type == CommandType.Else || Condition();
                    if (!frame.Branches[command.Indent]) frame.Pc = NextSibling(frame, frame.Pc, command.Indent);
                }
                return;
            case CommandType.Jump:
                if (Condition()) Jump(frame, command.Get<LabelReference>("Page")); return;
            case CommandType.Call:
                if (Condition())
                {
                    var target = command.Get<LabelReference>("Page");
                    var parameters = command.Get<List<LiveParser>>("Params").Select(p => Expressions.Evaluator.Evaluate(p).AsString()).ToArray();
                    Push(target.Page.Text, target.Label, parameters, frame.Sender, command.Get<LsbString>("Result").Text, null);
                }
                return;
            case CommandType.Exit: if (Condition()) Return(); return;
            case CommandType.While: if (!Condition()) frame.Pc = EndIndex(frame, command.Get<uint>("End")); return;
            case CommandType.WhileLoop:
                Evaluate(command, "Calc"); frame.Pc = checked((int)command.Get<uint>("Start")); return;
            case CommandType.Break: if (Condition()) frame.Pc = EndIndex(frame, command.Get<uint>("End")); return;
            case CommandType.Continue: if (Condition()) frame.Pc = checked((int)command.Get<uint>("Start")); return;
            case CommandType.Wait:
                if (Condition())
                {
                    var time = Evaluate(command, "Time").AsInt();
                    frame.Wait = new(() => Evaluate(command, "Calc", LmValue.From(true)).AsBool(), time > 0 ? Now + time : null, Evaluate(command, "StopEvent").AsBool());
                }
                return;
            case CommandType.GetProp: SetVariable(command.Get<LsbString>("VarName").Text, GetProperty(Evaluate(command, "ObjName").AsString(), PropertyDefaults.FromRuntimeId(Evaluate(command, "ObjProp").AsInt()))); return;
            case CommandType.SetProp: SetProperty(Evaluate(command, "ObjName").AsString(), PropertyDefaults.FromRuntimeId(Evaluate(command, "ObjProp").AsInt()), Evaluate(command, "Value")); return;
            case CommandType.PropMotion: CreatePropertyMotion(command); return;
            case CommandType.ObjDel:
                foreach (var name in EventGlyph.SplitParameters(Evaluate(command, "Name").AsString())) Scene.Delete(name); return;
            case CommandType.TextIns:
                var textTarget = Evaluate(command, "Target").AsString();
                var message = Scene.Find(textTarget) ?? Scene.Create(textTarget, SceneObjectKind.Message);
                var playback = new TextPlayback(command.Text!, Location!, Evaluate(command, "Hist", LmValue.From(true)).AsBool(), Now);
                message.TextPlayback = playback; message.Set(PropertyType.PR_TEXTPAUSED, false);
                playback.Prepare(this, message); StartTextPage(message, 0);
                if (Evaluate(command, "Wait").AsBool()) frame.Wait = new(() => !playback.Finished, null, Evaluate(command, "StopEvent").AsBool(), CommandType.TextIns, textTarget, message, playback);
                return;
            case CommandType.TextClr:
                if (Scene.Find(Evaluate(command, "Target").AsString()) is { } clearing) ClearText(clearing); return;
            case CommandType.ClrHist: ClearHistory(); return;
            case CommandType.FormatHist: RegisterHistory(Evaluate(command, "Name").AsString(), Evaluate(command, "Target", LmValue.Empty).AsString()); return;
            case CommandType.CallHist:
                ShowHistory(Evaluate(command, "Target").AsString(), Evaluate(command, "Index").AsInt(), Evaluate(command, "Count", -1).AsInt(),
                    Evaluate(command, "CutBreak").AsBool(), Evaluate(command, "FormatName", LmValue.Empty).AsString()); return;
            case CommandType.ClrRead: readMarks.Clear(); currentRead = null; readMessageBox = ""; return;
            case CommandType.GameSave:
                saveRequest = new(false, Evaluate(command, "No").AsInt(), Evaluate(command, "Caption").AsString(),
                    command.Get<LsbString>("Page").Text, command.Arguments.TryGetValue("Label", out var label) ? (uint)label : 0); return;
            case CommandType.GameLoad: saveRequest = new(true, Evaluate(command, "No").AsInt(), "", "", 0); return;
            case CommandType.SaveCabinet: case CommandType.LoadCabinet: Cabinet(command); return;
            case CommandType.MenuClose: CloseMenu(Evaluate(command, "Target").AsString()); return;
            case CommandType.MovieStop:
                var stopTarget = Evaluate(command, "Target").AsString();
                var stopTime = Math.Max(0, Evaluate(command, "Time").AsInt());
                if (Scene.Find(stopTarget) is not { } stopping) return;
                if (stopTime == 0) Scene.Delete(stopTarget);
                else
                {
                    if (mediaStops.ContainsKey(stopTarget)) return;
                    if (stopping.Cinema is { } stoppingCinema)
                    {
                        foreach (var sound in stoppingCinema.Sounds.Values) Audio.FadeOut(sound, stopTime);
                    }
                    else
                    {
                        // TLiveSound releases its public name immediately; another BGM may start while this one fades.
                        var retiringName = stopping.Kind == SceneObjectKind.Sound ? "\x01SCRAP_" + stopping.Name : null;
                        if (retiringName is not null) Scene.Rename(stopping, retiringName);
                        if (!MediaHost(stopping).FadeOut(stopTarget, stopTime, retiringName)) ReportUnimplemented("audio", "fade-out");
                    }
                    mediaStops[stopping.Name] = Now + stopTime;
                    if (Evaluate(command, "Wait").AsBool()) frame.Wait = new(() => Scene.Find(stopping.Name) == stopping, Now + stopTime, Evaluate(command, "StopEvent").AsBool(), CommandType.MovieStop, stopping.Name, stopping);
                }
                return;
            case CommandType.MediaPlay:
                var playTarget = Evaluate(command, "Target").AsString();
                if (Scene.Find(playTarget) is { Kind: SceneObjectKind.Image } imageTarget) { RestartImageAnimation(imageTarget); return; }
                if (Scene.Find(playTarget) is { Cinema: not null } cinemaTarget) { RestartCinema(cinemaTarget); return; }
                MediaHost(playTarget).Seek(playTarget, 0, Now); MediaHost(playTarget).Play(playTarget, Scene.Find(playTarget)?.Get(PropertyType.PR_REPEAT).AsBool() ?? false, Now);
                if (Scene.Find(playTarget) is { } playingSound) playingSound.MediaWasPlaying = MediaHost(playTarget).GetPlayback(playTarget).Playing;
                return;
            case CommandType.Flip:
                BeginFlip(frame, command); return;
            case CommandType.PCReset:
                ResetProgramCounter(command.Get<LabelReference>("Page"), command.Get<byte>("AllClear") != 0); return;
            case CommandType.Reset:
                ResetRuntime(frame, command.Get<LabelReference>("Page")); return;
            case CommandType.Terminate: State = VmState.Terminated; SaveStatus(); return;
            case CommandType.DoEvent: frame.Wait = new(() => false, Now, false, CommandType.DoEvent); return;
            default:
                if (ObjectKind(command.Type) is { } kind) CreateObject(command, kind);
                else ReportUnimplemented("cmd", command.Type.ToString());
                return;
        }
    }
    private static int NextSibling(Frame frame, int start, uint indent)
    {
        while (start < frame.Script.Commands.Count && frame.Script.Commands[start].Indent > indent) start++;
        return start;
    }
    private static int EndIndex(Frame frame, uint index) => index == uint.MaxValue ? frame.Script.Commands.Count : checked((int)index);
    private void Jump(Frame frame, LabelReference target)
    {
        var (path, script, pc) = Target(target.Page.Text, target.Label);
        frame.Path = path; frame.Script = script; frame.Pc = pc; frame.Branches.Clear(); frame.Wait = null;
    }
    private void ResetProgramCounter(LabelReference target, bool allClear)
    {
        // Events interrupt the regular execution stack; reset that suspended continuation.
        var firstEvent = frames.FindIndex(f => f.IsEvent);
        var regularEnd = firstEvent < 0 ? frames.Count : firstEvent;
        var index = allClear ? 0 : Math.Max(0, regularEnd - 1);
        var (path, script, pc) = Target(target.Page.Text, target.Label);
        for (var i = regularEnd - 1; i >= index; i--) if (i > 0) Expressions.Variables.ReturnFrom(i);
        if (index < frames.Count)
        {
            frames[index].Path = path; frames[index].Script = script; frames[index].Pc = pc; frames[index].Wait = null; frames[index].Branches.Clear();
            if (allClear && regularEnd > 1)
                for (var i = 1; i < regularEnd; i++) { Expressions.Variables.RemoveFrameDepth(1); frames.RemoveAt(1); }
        }
        else Push(path, (uint)pc, [], "", "", null);
    }
    private void BeginFlip(Frame frame, LsbCommand command)
    {
        var wipe = Evaluate(command, "Wipe").AsInt(); var time = Math.Max(0, Evaluate(command, "Time").AsInt());
        var targets = command.Get<List<LiveParser>>("Targets").SelectMany(p => EventGlyph.SplitParameters(Expressions.Evaluator.Evaluate(p).AsString())).ToArray();
        var stay = Evaluate(command, "Act").AsInt() != 0;
        if (wipe != 0 && time > 0) BeforeAnimatedFlip?.Invoke();
        foreach (var item in Scene.Objects.ToArray())
        {
            // TComFlip exchanges the two visual root lists; TLiveSound lives in the
            // scene's separate nonvisual list, even when a script supplies no parent.
            if (item.Kind == SceneObjectKind.Sound) continue;
            if (item.Parent == SceneGraph.BackSurface) Scene.Reparent(item, "");
            else if (item.Parent.Length == 0 && targets.Contains(item.Name, StringComparer.OrdinalIgnoreCase) != stay) Scene.Reparent(item, SceneGraph.BackSurface);
        }
        if (Evaluate(command, "Delete").AsBool()) foreach (var item in Scene.Children(SceneGraph.BackSurface).Where(o => o.Kind != SceneObjectKind.Sound).ToArray()) Scene.Delete(item.Name);
        var parameters = command.Arguments.TryGetValue("Param", out var parameterValue) && parameterValue is List<LiveParser> list ? list : [];
        Flip = new(wipe, Now, wipe == 0 ? 0 : time, Evaluate(command, "Reverse").AsBool(), targets)
        {
            Parameter0 = parameters.Count > 0 ? Expressions.Evaluator.Evaluate(parameters[0]).AsInt() : 0,
            Parameter1 = parameters.Count > 1 ? Expressions.Evaluator.Evaluate(parameters[1]).AsInt() : 0,
            Source = Evaluate(command, "Source", LmValue.Empty).AsString(), DifferenceOnly = Evaluate(command, "DifferenceOnly").AsBool()
        };
        RecordResourceRequest(Flip.Source, Location);
        if (wipe is < 0 or > 38) ReportUnimplemented("wipe", wipe.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (wipe != 0 && time > 0) frame.Wait = new(() => Now < Flip.StartMs + Flip.DurationMs, Now + time, Evaluate(command, "StopEvent").AsBool(), CommandType.Flip);
    }
    private static SceneObjectKind? ObjectKind(CommandType command) => command switch
    {
        CommandType.BoxNew => SceneObjectKind.Box, CommandType.ImgNew => SceneObjectKind.Image,
        CommandType.ParticleNew => SceneObjectKind.Particle, CommandType.FireNew => SceneObjectKind.Fire,
        CommandType.MemoNew => SceneObjectKind.Memo, CommandType.MapImgNew => SceneObjectKind.MapImage, CommandType.WaveNew => SceneObjectKind.Wave,
        CommandType.MesNew => SceneObjectKind.Message, CommandType.Timer => SceneObjectKind.Timer, CommandType.Sound => SceneObjectKind.Sound,
        CommandType.Cinema => SceneObjectKind.Cinema, CommandType.Movie => SceneObjectKind.Movie,
        CommandType.Caption => SceneObjectKind.Caption, CommandType.CGCaption => SceneObjectKind.CgCaption, CommandType.Menu => SceneObjectKind.Menu,
        CommandType.PrevMenuNew => SceneObjectKind.PreviewMenu, CommandType.Button => SceneObjectKind.Button, CommandType.TileNew => SceneObjectKind.Tile,
        CommandType.EditNew => SceneObjectKind.Edit, CommandType.SliderNew => SceneObjectKind.Slider, CommandType.ScrollbarNew => SceneObjectKind.Scrollbar,
        CommandType.GaugeNew => SceneObjectKind.Gauge, _ => null
    };
    private void Cabinet(LsbCommand command)
    {
        var nameExpression = command.Components.FirstOrDefault(p => p.Property == PropertyType.PR_NAME)?.Expression;
        var name = nameExpression is null || nameExpression.Operations.Count == 0 ? "" : Expressions.Evaluator.Evaluate(nameExpression).AsString();
        var targets = command.Get<List<LiveParser>>("Targets").SelectMany(p => EventGlyph.SplitParameters(Expressions.Evaluator.Evaluate(p).AsString())).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var exclude = Evaluate(command, "Act").AsBool();
        var save = command.Type == CommandType.SaveCabinet;
        var candidates = Scene.Children(save ? SceneGraph.BackSurface : name).Where(o => o.Kind != SceneObjectKind.Cabinet && targets.Contains(o.Name) != exclude).ToArray();
        if (name.Length == 0) return;
        if (save && candidates.Length > 0 && Scene.Find(name) is null) Scene.Create(name, SceneObjectKind.Cabinet, "\x03");
        if (Scene.Find(name) is not { Kind: SceneObjectKind.Cabinet }) return;
        foreach (var item in candidates)
        {
            Scene.Reparent(item, save ? name : SceneGraph.BackSurface);
            foreach (var nested in new[] { item }.Concat(Scene.DrawOrder(item.Name)))
            {
                if (save)
                {
                    nested.SuspendedAt = Now;
                    if (nested.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie) MediaHost(nested).SetPaused(nested.Name, true, Now);
                }
                else if (nested.SuspendedAt is { } started)
                {
                    nested.NextTimerTick += Now - started; nested.TextPlayback?.ShiftClock(Now - started); ShiftControlClock(nested, Now - started); nested.SuspendedAt = null;
                    if (mediaStops.ContainsKey(nested.Name)) mediaStops[nested.Name] += Now - started;
                    if (nested.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie) MediaHost(nested).SetPaused(nested.Name, nested.Get(PropertyType.PR_PAUSED).AsBool() || nested.Kind == SceneObjectKind.Movie && nested.Get(PropertyType.PR_ANIPAUSED).AsBool(), Now);
                }
            }
        }
        if (Scene.Children(name).Length == 0) Scene.Delete(name);
    }
}
