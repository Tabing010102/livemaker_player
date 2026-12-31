using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Control;

namespace LiveMaker.Player.Shell;

[SupportedOSPlatform("macos")]
internal sealed class MacDebugWindows(DebugCommandQueue port, PlayerLog log, DialogSlot? dialogs) : IDebugWindows
{
    private readonly MacToolWindow console = new("console", 920, 540);
    private readonly ConsoleHistory history = new();
    private MacVariableBrowser browser = new();
    private long sessionGeneration;
    private MacToolWindow? inspector, batch, cache;
    private MacToolWindow? saveLocation;
    private MacToolWindow? speed;
    private MacToolWindow? audio;
    private AudioDialogSnapshot? audioSnapshot;
    private int? pendingVolume;
    private MacToolWindow? agent;
    private AgentControlHost? agentHost;
    private SpeedDialogSnapshot? speedDraft;
    private SaveLocationUiSnapshot? saveLocationDraft;
    private MacSnapshotWindow? snapshots;
    private CacheDialogModel? draft;
    private long logCursor, cleared;
    private LogView? view;
    private CompletionCycle? completion;
    private ConsoleLocale Ui => port.Locale;
    public bool ConsoleVisible => console.Visible;

    public void ToggleConsole()
    {
        if (console.Visible) console.Hide();
        else console.Show(Ui[UiText.ConsoleTitle]);
    }
    public void OpenInspector() => (inspector ??= new("inspector", 1080, 640)).Show(Ui[UiText.InspectorTitle]);
    public void OpenCache(CacheDialogSnapshot snapshot)
    {
        cache ??= new("cache", 570, 405);
        if (!cache.Visible) draft = new(snapshot);
        cache.Show(Ui[UiText.CacheTitle]);
    }
    public void OpenSaveLocation(SaveLocationUiSnapshot snapshot)
    {
        saveLocation ??= new("save-location", 540, 310);
        saveLocationDraft = snapshot; saveLocation.Show(Ui[UiText.SaveLocTitle]); saveLocation.Changed();
    }
    public Task OpenSnapshots(string directory, string reply)
    {
        (snapshots ??= new(port, directory, new("snapshots", 1040, 410, 760, 340))).Show(reply);
        return Task.CompletedTask;
    }
    public void Poll()
    {
        if (sessionGeneration != port.SessionGeneration)
        {
            sessionGeneration = port.SessionGeneration;
            browser = new(); completion = null;
            batch?.Dispose(); batch = null;
            snapshots?.Window.Changed();
        }
        inspector?.SetSession(sessionGeneration);
        PollTool(console, UiText.ConsoleTitle, ConsoleAction);
        if (inspector != null) PollTool(inspector, UiText.InspectorTitle, (s, action, a) =>
        {
            if (action == "batch")
            {
                browser.BeginBatch();
                (batch ??= new("batch", 620, 460)).Show(Ui[UiText.BatchTitle]);
                batch.Changed();
                return null;
            }
            if (action == "closed") { batch?.Hide(); s.Variables.HideBrowser(); return null; }
            return browser.Inspect(s, Ui, action, a);
        });
        if (batch != null) PollTool(batch, UiText.BatchTitle, (s, action, a) =>
        {
            if (action == "closed") return null;
            var result = browser.Batch(s, action, a);
            if (action == "apply" && result is DebugReply { Success: true }) { batch.Hide(); inspector?.Changed(); }
            return result;
        });
        if (cache != null) PollTool(cache, UiText.CacheTitle, CacheAction);
        if (saveLocation != null) PollTool(saveLocation, UiText.SaveLocTitle, SaveLocationAction);
        if (speed != null) PollTool(speed, UiText.SpeedDialogTitle, SpeedAction);
        if (audio != null) PollTool(audio, UiText.AudioDialogTitle, AudioAction);
        if (agent != null) PollTool(agent, UiText.AgentTitle, AgentAction);
        if (snapshots != null) PollTool(snapshots.Window, UiText.SnapTitle, snapshots.Action);
    }

    private void PollTool(MacToolWindow window, UiText title, Func<DebugSession, string, JsonElement, object?> handler)
    {
        // Range input can arrive much faster than frames. Keep it out of the command queue.
        long generation = sessionGeneration;
        bool sessionBound = window == inspector || window == batch;
        window.Poll((action, args) => window == audio && action == "volume" ? LiveVolume(args) : port.Post<object?>(s =>
        {
            if (sessionBound && generation != s.SessionGeneration && action != "labels") return null;
            switch (action)
            {
                case "labels": return MacToolWindow.Labels(Ui);
                case "toggleConsole": ToggleConsole(); return null;
                case "hide": window.Hide(); return handler(s, "closed", args);
                case "copy": MacToolWindow.lm_tool_copy(args.GetString()!); return null;
                default: return handler(s, action, args);
            }
        }));
        if (window.Visible) window.Title(Ui[title]);
    }

    private object? ConsoleAction(DebugSession session, string action, JsonElement args)
    {
        switch (action)
        {
            case "state":
                var status = session.Status();
                var player = status.Player;
                var lines = log.Read(ref logCursor, ref view, out bool reset, cleared);
                var menus = ConsoleMenu.Build(Ui, status, args.GetProperty("scroll").GetBoolean(), args.GetProperty("wrap").GetBoolean());
                return new { lines = lines.Select(l => l.DisplayText()), reset, menus, language = Ui.Code,
                    status = string.Join("   ·   ", new[] { status.State.ToString(), status.Location?.ToString(),
                        player == null ? null : $"{player.ActualFps} FPS · {WindowCaption.SpeedLabel(player.Speed, player.SpeedIsMax, player.ActualSpeed, player.SpeedStationary)}", player?.LanguageName ?? Ui[UiText.COriginal], player?.Font ?? Ui[UiText.DefaultFont] }.OfType<string>()) };
            case "run":
                var command = args.GetString()!;
                history.Remember(command); completion = null;
                return MacToolWindow.Later(port.Submit(command));
            case "history": return history.Browse(args.GetProperty("text").GetString()!, args.GetProperty("direction").GetInt32());
            case "hint":
                completion = null;
                return ConsoleHint.For(Ui, args.GetProperty("text").GetString()!, args.GetProperty("caret").GetInt32()).Text;
            case "complete":
                var word = CompletionWord.At(args.GetProperty("text").GetString()!, args.GetProperty("caret").GetInt32());
                if (completion == null)
                {
                    var choices = word.Candidates(word.IsDynamic ? session.Candidates(word.Command, word.Prefix) : null);
                    if (choices.Length == 0) return null;
                    completion = new(word, choices);
                }
                var next = completion.Step(args.GetProperty("direction").GetInt32());
                return new { next.Text, next.Caret, hint = completion.Hint(Ui) };
            case "clear": cleared = log.LatestSequence; view = null; return null;
            case "menu": return RunMenu(session, args.GetString()!);
            case "closed": return null;
            default: throw new ArgumentException(action);
        }
    }

    private object? RunMenu(DebugSession session, string id)
    {
        var status = session.Status();
        static IEnumerable<ConsoleMenuItem> Leaves(ConsoleMenuItem[] menu) =>
            menu.SelectMany(m => m.Items == null ? [m] : Leaves(m.Items));
        var item = Leaves(ConsoleMenu.Build(Ui, status, false, false)).FirstOrDefault(i => i.Id == id && i.Enabled);
        if (item == null) return null;
        bool Busy() => dialogs?.RaiseIfBusy() == true;
        if (item.Command is { } command)
        {
            if (command == "quit" && !MacDialogs.Confirm(Ui[UiText.CConfirmQuit], Ui)) return null;
            if (item.OpenTitle is { } name && (Busy() || !GameOpening.Confirm(0, name, Ui))) return null;
            if (item.SecondCommand is not { } second) return MacToolWindow.Later(port.Submit(command));
            var reply = session.Command(command);
            return reply.Success ? session.Command(second) : reply;
        }
        var p = status.Player;
        switch (id)
        {
            case nameof(UiText.PathOpen):
                if (!Busy() && MacDialogs.ChooseGame(Ui) is { } game && GameOpening.Confirm(0, Path.GetFileName(game), Ui))
                    return session.Command("open " + CompletionWord.Quote(game, true));
                break;
            case nameof(UiText.PathAddMenu):
                if (!Busy() && MacDialogs.ChooseTranslation(Ui, p!.GameDirectory!) is { } folder)
                    return session.Command("language add " + CompletionWord.Quote(folder, true));
                break;
            case nameof(UiText.AssetsAddMenu):
                if (!Busy() && MacDialogs.ChooseDirectory(p!.GameDirectory) is { } pack)
                    return session.Command("assets add " + CompletionWord.Quote(pack, true));
                break;
            case nameof(UiText.PathShotAs):
                if (!Busy() && MacDialogs.Select(PathDialogKind.SaveFile, GameScreenshots.NextName(), "PNG|*.png",
                    Directory.CreateDirectory(Path.Combine(p!.DataDirectory, "screenshots")).FullName) is { } file)
                    return session.Command("shot " + CompletionWord.Quote(file, true));
                break;
            default:
                string? path = id switch
                {
                    nameof(UiText.CShotFolder) => Directory.CreateDirectory(Path.Combine(p!.DataDirectory, "screenshots")).FullName,
                    nameof(UiText.CSaveFolder) => p!.SaveDirectory,
                    nameof(UiText.SaveLocMenu) => null,
                    nameof(UiText.CLogFile) => status.LogPath,
                    nameof(UiText.CLogFolder) => Path.GetDirectoryName(status.LogPath),
                    nameof(UiText.PsFolder) => Directory.CreateDirectory(PerformanceRecording.DirectoryForLog(status.LogPath)).FullName,
                    _ => null
                };
                if (path != null) Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { path } })?.Dispose();
                if (id == nameof(UiText.SaveLocMenu)) return session.Command("savedir edit");
                break;
        }
        return null;
    }

    private object? CacheAction(DebugSession session, string action, JsonElement args)
    {
        var model = draft!;
        switch (action)
        {
            case "open":
            case "restore":
            case "preset":
                if (action == "restore") model.Restore();
                if (action == "preset") model.Select(args.GetInt32());
                return new { model.Values, model.Never, model.Tier, tiers = CacheBudgets.Tiers.Select(n => new { n, label = CacheBudgets.Label(Ui, n, true), budgets = CacheBudgets.ForTier(n) }) };
            case "usage":
                var usage = session.CacheSnapshot().Usage;
                return new { language = Ui.Code, rows = usage.IsDefaultOrEmpty ? null : usage.Select(u => new { u.Bytes, u.PinnedBytes }) };
            case "apply":
                args.GetProperty("values").Deserialize<string[]>()!.CopyTo(model.Values, 0);
                model.Never = args.GetProperty("never").GetBoolean();
                if (!model.Prepare(out var commands, out int error))
                    throw new FormatException(error == CacheDialogModel.Idle ? Ui[UiText.CacheIdleError] : Ui.Format(UiText.CacheBudgetError, Ui[CacheDialogModel.Names[error]]));
                foreach (string cmd in commands) if (session.Command(cmd) is { Success: false } failed) throw new FormatException(failed.Text);
                cache!.Hide(); return null;
            case "closed": return null;
            default: throw new ArgumentException(action);
        }
    }

    private object? SaveLocationAction(DebugSession session, string action, JsonElement args)
    {
        switch (action)
        {
            case "open": return saveLocationDraft;
            case "apply":
                var edit = args.Deserialize<SaveLocationEdit>() ?? throw new InvalidDataException("Invalid save location edit.");
                return MacToolWindow.Later(port.ApplySaveLocation(edit), reply =>
                {
                    if (reply.Success) saveLocation!.Hide();
                    return reply;
                });
            case "browse": return MacDialogs.ChooseDirectory(saveLocationDraft?.CustomPath);
            case "hide": return null;
            case "closed": return null;
            default: throw new ArgumentException(action);
        }
    }

    public void OpenSpeedDialog(SpeedDialogSnapshot snapshot)
    {
        speed ??= new("speed", 400, 178); speedDraft = snapshot; speed.Show(Ui[UiText.SpeedDialogTitle]); speed.Changed();
    }

    public void OpenAudioDialog(AudioDialogSnapshot snapshot)
    {
        audio ??= new("audio", 380, 154);
        audioSnapshot = snapshot;
        bool visible = audio.Visible;
        audio.Show(Ui[UiText.AudioDialogTitle]);
        if (visible) audio.Changed();
    }

    private Task<object?> LiveVolume(JsonElement args)
    {
        int volume = args.GetProperty("volume").GetInt32();
        bool commitNow = args.GetProperty("commitNow").GetBoolean();
        pendingVolume = commitNow ? null : volume;
        audioSnapshot?.SubmitLiveVolume?.Invoke(volume, commitNow);
        return Task.FromResult<object?>(null);
    }

    private object? AudioAction(DebugSession session, string action, JsonElement args)
    {
        switch (action)
        {
            case "state":
                var player = session.Status().Player;
                return new { volume = player?.MasterVolume ?? audioSnapshot!.Volume, muted = player?.Muted ?? audioSnapshot!.Muted,
                    version = player?.AudioVersion ?? audioSnapshot!.Version, language = Ui.Code };
            case "mute": return MacToolWindow.Later(port.Submit(args.GetBoolean() ? "mute on" : "mute off"));
            case "reset": return MacToolWindow.Later(port.Submit("volume reset"));
            case "closed":
                if (pendingVolume is int pos) audioSnapshot?.SubmitLiveVolume?.Invoke(pos, true);
                pendingVolume = null;
                return null;
            default: throw new ArgumentException(action);
        }
    }

    public void AttachAgentControl(AgentControlHost host) { agentHost = host; agent ??= new("agent-control", 640, 520); }
    public void OpenAgentControl(AgentControlHost host) { AttachAgentControl(host); agent!.Show(Ui[UiText.AgentTitle]); agent.Changed(); }

    private object? AgentAction(DebugSession session, string action, JsonElement args)
    {
        if (agentHost is null) return null;
        switch (action)
        {
            case "open": return AgentState();
            case "state": return AgentState();
            case "cli": agentHost.SetCli(args.GetBoolean()); break;
            case "mcp": agentHost.SetMcp(args.GetBoolean()); break;
            case "readonly": agentHost.SetReadOnly(args.GetBoolean()); break;
            case "pause": agentHost.SetPaused(args.GetBoolean()); break;
            case "http": agentHost.SetHttp(args.GetProperty("enabled").GetBoolean(), args.GetProperty("port").GetInt32()); break;
            case "copy": MacToolWindow.lm_tool_copy(args.GetString() ?? ""); break;
            case "clear": agentHost.ClearAudit(); break;
            case "closed": return null;
            default: throw new ArgumentException(action);
        }
        return AgentState();

        JsonObject AgentState()
        {
            var snapshot = agentHost.Snapshot();
            return new JsonObject
            {
                ["state"] = new JsonObject
                {
                    ["pid"] = snapshot.Pid, ["endpoint"] = snapshot.Endpoint, ["httpUrl"] = snapshot.HttpUrl,
                    ["cliEnabled"] = snapshot.CliEnabled, ["mcpEnabled"] = snapshot.McpEnabled, ["httpEnabled"] = snapshot.HttpEnabled,
                    ["httpPort"] = snapshot.HttpPort, ["readOnly"] = snapshot.ReadOnly, ["paused"] = snapshot.Paused,
                    ["requests"] = new JsonArray(snapshot.Requests.Select(request => (JsonNode?)new JsonObject
                    {
                        ["time"] = request.Time, ["source"] = request.Source, ["action"] = request.Action,
                        ["durationMs"] = request.DurationMs, ["result"] = request.Result
                    }).ToArray()), ["auditSequence"] = snapshot.AuditSequence
                },
                ["language"] = Ui.Code, ["stdioConfiguration"] = agentHost.StdioConfiguration(), ["httpConfiguration"] = agentHost.HttpConfiguration()
            };
        }
    }

    private object? SpeedAction(DebugSession session, string action, JsonElement args)
    {
        switch (action)
        {
            case "language": return Ui.Code;
            case "open": return new { speed = speedDraft?.Speed ?? 1, isMax = speedDraft?.IsMax == true, language = Ui.Code };
            case "apply":
                bool max = args.GetProperty("max").GetBoolean();
                string value = args.GetProperty("value").GetString() ?? "";
                string command = max ? "speed max" : "speed " + value;
                return MacToolWindow.Later(port.Submit(command), reply => { if (reply.Success) speed!.Hide(); return reply; });
            case "hide": speed!.Hide(); return null;
            case "closed": return null;
            default: throw new ArgumentException(action);
        }
    }

    public void Dispose() { snapshots?.Dispose(); batch?.Dispose(); inspector?.Dispose(); cache?.Dispose(); saveLocation?.Dispose(); speed?.Dispose(); audio?.Dispose(); agent?.Dispose(); console.Dispose(); }
}
