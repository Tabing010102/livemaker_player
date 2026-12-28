using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Control;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Automation;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Snapshots;

namespace LiveMaker.Player.Control;

public sealed record AgentRequestLog(DateTimeOffset Time, string Source, string Action, double DurationMs, string Result);

public sealed record AgentControlSnapshot(int Pid, string Endpoint, string? HttpUrl, bool CliEnabled, bool McpEnabled, bool HttpEnabled,
    int HttpPort, bool ReadOnly, bool Paused, IReadOnlyList<AgentRequestLog> Requests)
{
    public static AgentControlSnapshot Empty { get; } = new(Environment.ProcessId, "", null, false, false, false, 0, false, false, []);
}

/// <summary>Owns the transport threads and keeps all VM work on the game thread.</summary>
internal sealed class AgentControlHost : IDisposable
{
    private readonly string gamePath;
    private readonly string title;
    private readonly string dataRoot;
    private readonly PlayerLog log;
    private readonly AgentControlRuntime runtime;
    private readonly Lock gate = new();
    private readonly Queue<AgentRequestLog> audit = new();
    private AgentControlSettings settings;
    private ControlInstance instance;
    private ControlIpcServer? ipc;
    private PlayerMcpHttpServer? http;
    private AgentControlSnapshot snapshot = AgentControlSnapshot.Empty;
    private Action? openWindow;
    private bool disposed;
    private bool controlSuspended;
    private bool vmPausedByAgent;
    private int stepFrames;

    internal AgentControlHost(GameOptions options, string gamePath, string? title, string dataRoot, PlayerLog log,
        Func<string, DebugReply?>? command = null)
    {
        this.gamePath = gamePath; this.title = title ?? Path.GetFileNameWithoutExtension(gamePath); this.dataRoot = dataRoot; this.log = log;
        settings = Resolve(options);
        runtime = new(() => Settings.ReadOnly, () => controlSuspended, command, () => vmPausedByAgent, SetVmPaused, StepVm, log);
        instance = ControlInstanceRegistry.Create(gamePath, this.title, settings.CliEnabled, settings.McpEnabled, settings.HttpEnabled, null, settings.ReadOnly);
    }

    internal AgentControlSettings Settings { get { lock (gate) return settings; } }
    internal ControlInstance Instance { get { lock (gate) return instance; } }
    internal AgentControlSnapshot Snapshot() => Volatile.Read(ref snapshot);
    internal void SetSnapshotForTesting(AgentControlSnapshot value) => Volatile.Write(ref snapshot, value);
    internal bool Paused => Snapshot().Paused;
    internal bool VmPausedByAgent => Volatile.Read(ref vmPausedByAgent);
    internal void AttachWindow(Action open) => openWindow = open;
    internal void AttachSession(DebugSession session, SnapshotCommands? snapshots) => runtime.AttachSession(session.Variables, snapshots);

    internal void Start()
    {
        lock (gate)
        {
            ipc = new(instance.Endpoint, instance.Token, HandleIpcAsync); ipc.Start();
            if (settings.McpEnabled && settings.HttpEnabled) StartHttpLocked();
            PublishLocked();
        }
        log.Write(LogLevel.Info, LogSource.Player, $"Agent control endpoint ready: {instance.Endpoint}");
    }

    internal void Drain(GameFrame frame, PresentationRenderer renderer)
    {
        runtime.Drain(frame, renderer);
        UpdateSnapshot(controlSuspended);
    }

    internal void AfterFrame()
    {
        if (stepFrames > 0 && Interlocked.Decrement(ref stepFrames) <= 0) SetVmPaused(true);
    }

    internal string ExecuteConsole(string[] args)
    {
        if (args.Length == 0)
        {
            openWindow?.Invoke();
            return "Opened Agent Control.";
        }
        if (args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            var s = Snapshot(); return string.Create(CultureInfo.InvariantCulture, $"CLI={(s.CliEnabled ? "on" : "off")} MCP={(s.McpEnabled ? "on" : "off")} HTTP={(s.HttpEnabled ? s.HttpUrl ?? "starting" : "off")} Readonly={(s.ReadOnly ? "on" : "off")} Paused={(s.Paused ? "yes" : "no")}");
        }
        if (args.Length < 2 && args[0] is not "status") throw new FormatException("Usage: agent [status|cli on|off|mcp on|off|http on|off [PORT]|readonly on|off]");
        bool enabled = args[1].Equals("on", StringComparison.OrdinalIgnoreCase);
        if (!enabled && !args[1].Equals("off", StringComparison.OrdinalIgnoreCase)) throw new FormatException("Expected on or off.");
        switch (args[0].ToLowerInvariant())
        {
            case "cli": SetCli(enabled); break;
            case "mcp": SetMcp(enabled); break;
            case "http":
                int port = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : Settings.HttpPort;
                SetHttp(enabled, port); break;
            case "readonly": SetReadOnly(enabled); break;
            default: throw new FormatException("Unknown agent setting: " + args[0]);
        }
        return SnapshotLine();
    }

    internal void SetCli(bool enabled) => Change(s => s with { CliEnabled = enabled });
    internal void SetMcp(bool enabled) => Change(s => s with { McpEnabled = enabled, HttpEnabled = enabled && s.HttpEnabled });
    internal void SetReadOnly(bool enabled) => Change(s => s with { ReadOnly = enabled });
    internal void SetPaused(bool paused) { Volatile.Write(ref controlSuspended, paused); UpdateSnapshot(paused); }
    internal void TogglePaused() => SetPaused(!Snapshot().Paused);
    internal void ClearAudit() { lock (gate) { audit.Clear(); UpdateSnapshotLocked(controlSuspended); } }
    internal void SetHttp(bool enabled, int port)
    {
        if (port is not 0 and < 1024 or > 65535) throw new FormatException("Port must be 0 (auto) or 1024–65535.");
        lock (gate)
        {
            if (!settings.McpEnabled && enabled) throw new InvalidOperationException("Enable MCP before enabling HTTP.");
            StopHttpLocked(); settings = settings with { HttpEnabled = enabled, HttpPort = port };
            if (enabled) StartHttpLocked(); PublishLocked(); SaveLocked();
        }
    }

    private void Change(Func<AgentControlSettings, AgentControlSettings> change)
    {
        lock (gate)
        {
            var next = change(settings);
            if (!next.McpEnabled) next = next with { HttpEnabled = false };
            if (next.HttpEnabled && next.HttpPort is not 0 and < 1024 or > 65535) throw new FormatException("Port must be 0 (auto) or 1024–65535.");
            bool restartHttp = next.HttpEnabled != settings.HttpEnabled || next.HttpPort != settings.HttpPort || next.McpEnabled != settings.McpEnabled;
            if (restartHttp) StopHttpLocked(); settings = next;
            if (settings.McpEnabled && settings.HttpEnabled) StartHttpLocked(); PublishLocked(); SaveLocked();
        }
    }

    private Task<ControlIpcResponse> HandleIpcAsync(ControlIpcRequest request, CancellationToken cancellationToken)
    {
        string source = request.Client switch { "mcp-stdio" => "MCP-stdio", "mcp-http" => "MCP-HTTP", _ => "CLI" };
        var current = Settings;
        if (request.Client == "cli" && !current.CliEnabled) return Task.FromResult(Failure(request, "disabled", "CLI control is disabled."));
        if (request.Client.StartsWith("mcp", StringComparison.Ordinal) && !current.McpEnabled)
            return Task.FromResult(Failure(request, "disabled", "MCP is disabled. Enable it in Agent control or launch with --mcp."));
        if (controlSuspended && request.Method is not ("status" or "scene" or "vars_find" or "vars_get" or "logs" or "screenshot" or "resume"))
            return Task.FromResult(Failure(request, "paused", "External control is paused by the user."));
        return RunAndAuditAsync(request, source, cancellationToken);
    }

    private async Task<ControlIpcResponse> RunAndAuditAsync(ControlIpcRequest request, string source, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        ControlIpcResponse response;
        try { response = await runtime.Enqueue(request, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { response = Failure(request, "timeout", "The request timed out."); }
        catch (Exception e) { response = Failure(request, "failed", e.Message); }
        string result = response.Error is null ? "成功" : response.Error.Code switch { "read_only" => "只读拒绝", "paused" => "暂停拒绝", "timeout" => "超时", _ => "失败: " + response.Error.Message };
        lock (gate)
        {
            if (audit.Count == 200) audit.Dequeue();
            audit.Enqueue(new(DateTimeOffset.Now, source, request.Method, timer.Elapsed.TotalMilliseconds, result));
            UpdateSnapshotLocked(controlSuspended);
        }
        return response;
    }

    internal async Task<McpJsonRpcResponse> HandleMcpAsync(McpJsonRpcRequest request, string client)
    {
        if (request.Method.StartsWith("notifications/", StringComparison.Ordinal)) return new("2.0", request.Id);
        if (request.Method == "initialize") return Ok(request, ControlJson.McpInitialize());
        if (request.Method == "ping") return Ok(request, ControlJson.Empty());
        if (request.Method == "tools/list") return Ok(request, ControlJson.McpTools(McpToolCatalog.Tools));
        if (request.Method != "tools/call") return new("2.0", request.Id, Error: new(-32601, "Unknown MCP method."));
        string name = request.Params.TryGetProperty("name", out var nameNode) ? nameNode.GetString() ?? "" : "";
        if (McpToolCatalog.Find(name) is null) return new("2.0", request.Id, Error: new(-32602, "Unknown MCP tool."));
        JsonElement args = request.Params.TryGetProperty("arguments", out var argumentNode) ? argumentNode : EmptyObject();
        if (name == "lm_instances") return Ok(request, ControlJson.McpContent(new McpContentBlock("text", JsonSerializer.Serialize(ControlInstanceRegistry.List(), ControlJsonContext.Default.ControlInstanceArray))));
        if (name == "lm_launch")
        {
            string game = args.GetProperty("game").GetString() ?? throw new InvalidOperationException("lm_launch requires game.");
            bool hidden = args.TryGetProperty("hidden", out var hiddenNode) && hiddenNode.ValueKind == JsonValueKind.True;
            var psi = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("Player path is unavailable.")) { UseShellExecute = false, CreateNoWindow = hidden };
            psi.ArgumentList.Add(Path.GetFullPath(game)); psi.ArgumentList.Add("--control"); psi.ArgumentList.Add("--mcp"); if (hidden) psi.ArgumentList.Add("--hidden");
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start the Player.");
            ControlInstance? launched = null; long deadline = Environment.TickCount64 + 10000;
            while (launched is null && Environment.TickCount64 < deadline) { launched = ControlInstanceRegistry.List().FirstOrDefault(item => item.Pid == process.Id); if (launched is null) await Task.Delay(25).ConfigureAwait(false); }
            if (launched is null) return new("2.0", request.Id, Error: new(-32000, "Timed out waiting for the launched Player."));
            return Ok(request, ControlJson.McpContent(new McpContentBlock("text", JsonSerializer.Serialize(launched, ControlJsonContext.Default.ControlInstance))));
        }
        string method = name switch
        {
            "lm_observe" => args.TryGetProperty("view", out var view) && view.GetString() is "scene" or "targets" ? "scene" : "status",
            "lm_screenshot" => "screenshot", "lm_input" => args.GetProperty("action").GetString() ?? "click", "lm_wait" => "wait",
            "lm_flow" => args.GetProperty("action").GetString() ?? "status", "lm_vars" => args.GetProperty("action").GetString() ?? "vars_find",
            "lm_snapshot" => "snapshots_" + (args.TryGetProperty("action", out var snap) ? snap.GetString() : "list"), "lm_command" => "cmd", _ => name
        };
        long id = request.Id.ValueKind == JsonValueKind.Number && request.Id.TryGetInt64(out long parsed) ? parsed : Environment.TickCount64;
        var control = new ControlIpcRequest("2.0", id, instance.Token, client, method, args);
        ControlIpcResponse reply = await HandleIpcAsync(control, CancellationToken.None).ConfigureAwait(false);
        if (reply.Error is { } error) return new("2.0", request.Id, Error: new(-32000, error.Message));
        if (name == "lm_screenshot" && reply.Result is { } image && image.TryGetProperty("base64", out var data))
            return Ok(request, ControlJson.McpContent(new McpContentBlock("image", Data: data.GetString(), MimeType: "image/png")));
        return Ok(request, ControlJson.McpContent(new McpContentBlock("text", reply.Result?.GetRawText() ?? "null")));
    }

    private void StartHttpLocked()
    {
        if (http is not null) return;
        http = new(settings.HttpPort, instance.Token, request => HandleMcpAsync(request, "mcp-http")); http.Start();
        instance = instance with { HttpEnabled = true, HttpUrl = http.Url };
    }
    private void StopHttpLocked() { http?.Dispose(); http = null; instance = instance with { HttpEnabled = false, HttpUrl = null }; }
    private void PublishLocked() { instance = instance with { CliEnabled = settings.CliEnabled, McpEnabled = settings.McpEnabled, HttpEnabled = http is not null, HttpUrl = http?.Url, ReadOnly = settings.ReadOnly }; ControlInstanceRegistry.Publish(instance); UpdateSnapshotLocked(controlSuspended); }
    private void SaveLocked() { try { AgentControlSettingsStore.Save(Core.Host.PlayerDataPaths.Root, settings); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Write(LogLevel.Warn, LogSource.Player, e.Message); } }
    private void UpdateSnapshot(bool paused) { lock (gate) UpdateSnapshotLocked(paused); }
    private void UpdateSnapshotLocked(bool paused) => Volatile.Write(ref snapshot, new(instance.Pid, instance.Endpoint, instance.HttpUrl, settings.CliEnabled, settings.McpEnabled, http is not null, http?.Port ?? settings.HttpPort, settings.ReadOnly, paused, audit.ToArray()));
    private void SetVmPaused(bool value) { Volatile.Write(ref vmPausedByAgent, value); }
    private void StepVm(int frames)
    {
        // The request is drained before the paused frame's VM stage. Keep that
        // boundary and run the requested number of complete following frames.
        int boundary = vmPausedByAgent ? 1 : 0;
        Interlocked.Exchange(ref stepFrames, Math.Max(1, frames) + boundary);
        SetVmPaused(false);
    }
    private string SnapshotLine() { var s = Snapshot(); return string.Create(CultureInfo.InvariantCulture, $"CLI={(s.CliEnabled ? "on" : "off")} MCP={(s.McpEnabled ? "on" : "off")} HTTP={(s.HttpEnabled ? s.HttpUrl : "off")} Readonly={(s.ReadOnly ? "on" : "off")} Paused={(s.Paused ? "yes" : "no")}"); }
    private AgentControlSettings Resolve(GameOptions options)
    {
        string settingsPath = AgentControlSettingsStore.PathFor(Core.Host.PlayerDataPaths.Root);
        var saved = File.Exists(settingsPath) ? AgentControlSettingsStore.Load(Core.Host.PlayerDataPaths.Root) : (options.AllowsDeveloperWindows ? AgentControlSettings.InteractiveDefault : AgentControlSettings.HeadlessDefault);
        if (Environment.GetEnvironmentVariable("LM_CONTROL") == "1") saved = saved with { CliEnabled = true };
        return saved with
        {
            CliEnabled = options.ControlEnabled ?? saved.CliEnabled,
            McpEnabled = options.McpEnabled ?? saved.McpEnabled,
            HttpEnabled = options.McpHttpEnabled ?? saved.HttpEnabled,
            HttpPort = options.McpHttpPort ?? saved.HttpPort,
            ReadOnly = options.ControlReadOnly || saved.ReadOnly
        };
    }
    private static ControlIpcResponse Failure(ControlIpcRequest request, string code, string message) => new(request.Jsonrpc, request.Id, Error: new(code, message));
    private static McpJsonRpcResponse Ok(McpJsonRpcRequest request, JsonObject result) => new("2.0", request.Id, ControlJson.ToElement(result));
    private static JsonElement EmptyObject() => JsonDocument.Parse("{}").RootElement.Clone();

    public void Dispose()
    {
        lock (gate) { if (disposed) return; disposed = true; StopHttpLocked(); }
        ipc?.DisposeAsync().AsTask().GetAwaiter().GetResult(); ControlInstanceRegistry.Remove(instance.Pid);
    }
}

internal sealed class AgentControlRuntime
{
    private sealed record Pending(ControlIpcRequest Request, TaskCompletionSource<ControlIpcResponse> Reply, long EnqueuedTick);
    private readonly Queue<Pending> pending = new();
    private readonly Lock gate = new();
    private GameFrame? frame;
    private PresentationRenderer? renderer;
    private long startedAt;
    internal bool Paused => vmPaused();
    private readonly Func<bool> readOnly;
    private readonly Func<bool> controlSuspended;
    private readonly Func<bool> vmPaused;
    private readonly Func<string, DebugReply?>? command;
    private readonly Action<bool> setVmPaused;
    private readonly Action<int> stepVm;
    private readonly PlayerLog log;
    private VariableInspector? inspector;
    private SnapshotCommands? snapshots;
    private ActiveInput? activeInput;
    private sealed record ActiveInput(Pending Pending, Vector2 Start, Vector2 End, int[] Keys, bool Right);
    internal AgentControlRuntime(Func<bool> readOnly, Func<bool> controlSuspended, Func<string, DebugReply?>? command,
        Func<bool> vmPaused, Action<bool> setVmPaused, Action<int> stepVm, PlayerLog log) =>
        (this.readOnly, this.controlSuspended, this.command, this.vmPaused, this.setVmPaused, this.stepVm, this.log) =
        (readOnly, controlSuspended, command, vmPaused, setVmPaused, stepVm, log);

    internal Task<ControlIpcResponse> Enqueue(ControlIpcRequest request, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<ControlIpcResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) pending.Enqueue(new(request, tcs, Environment.TickCount64));
        if (cancellationToken.CanBeCanceled) cancellationToken.Register(() => tcs.TrySetResult(new(request.Jsonrpc, request.Id, Error: new("timeout", "The request timed out."))));
        return tcs.Task;
    }
    internal void AttachSession(VariableInspector variables, SnapshotCommands? snapshots) { inspector = variables; this.snapshots = snapshots; }
    internal void Drain(GameFrame current, PresentationRenderer currentRenderer)
    {
        frame = current; renderer = currentRenderer; startedAt = current.Now;
        CompleteInput();
        for (int i = 0; i < 32; i++)
        {
            Pending? item; lock (gate) { if (!pending.TryDequeue(out item)) break; }
            if (item.Reply.Task.IsCompleted) continue;
            if (readOnly() && item.Request.Method is "click" or "drag" or "key") { item.Reply.TrySetResult(Failure(item.Request, "read_only", "The Player is in read-only mode.")); continue; }
            if (vmPaused() && item.Request.Method is "click" or "drag" or "key") { item.Reply.TrySetResult(Failure(item.Request, "paused", "The VM is paused by the Agent.")); continue; }
            if (IsCrossFrameInput(item.Request))
            {
                BeginInput(item); break;
            }
            if (item.Request.Method == "wait")
            {
                int timeout = item.Request.Params.TryGetProperty("timeoutMs", out var timeoutValue) && timeoutValue.TryGetInt32(out int timeoutMs) ? timeoutMs : 10000;
                int durationMs = 0; bool hasMs = item.Request.Params.TryGetProperty("ms", out var durationValue) && durationValue.TryGetInt32(out durationMs);
                bool hasPredicate = item.Request.Params.EnumerateObject().Any(property => property.Name is "text" or "target" or "menu" or "page" or "waitingForInput" or "idle" or "flipDone");
                bool hasCondition = hasMs || hasPredicate;
                bool elapsed = hasMs && Environment.TickCount64 - item.EnqueuedTick >= Math.Max(0, durationMs);
                if (!hasCondition || hasMs && elapsed && (!hasPredicate || WaitCondition(item.Request)) || !hasMs && hasPredicate && WaitCondition(item.Request)) item.Reply.TrySetResult(Ok(item.Request, Status()));
                else if (Environment.TickCount64 - item.EnqueuedTick >= Math.Max(0, timeout))
                    item.Reply.TrySetResult(Ok(item.Request, Status(timedOut: true)));
                else { lock (gate) pending.Enqueue(item); break; }
                continue;
            }
            try { item.Reply.TrySetResult(Handle(item.Request)); } catch (Exception e) { item.Reply.TrySetResult(new(item.Request.Jsonrpc, item.Request.Id, Error: new("failed", e.Message))); }
        }
    }

    private bool WaitCondition(ControlIpcRequest request)
    {
        if (frame is null) return false;
        bool matched = false;
        if (request.Params.TryGetProperty("text", out var text) && text.GetString() is { Length: > 0 } needle) { matched = true; if (!frame.Vm.Scene.DrawOrder().Any(o => o.TextPlayback?.VisibleText.Contains(needle, StringComparison.Ordinal) == true)) return false; }
        if (request.Params.TryGetProperty("target", out var target) && target.GetString() is { Length: > 0 } name) { matched = true; if (!frame.Presenter.Hits.Any(h => h.Owner.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || h.MenuIndex >= 0 && h.MenuIndex < h.Owner.MenuItems.Count && h.Owner.MenuItems[h.MenuIndex].Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return false; }
        if (request.Params.TryGetProperty("menu", out var menu)) { matched = true; if (!frame.Vm.Scene.Objects.Any(o => o.Kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu && frame.Vm.IsInputAvailable(o) && (menu.ValueKind != JsonValueKind.String || o.Name.Equals(menu.GetString(), StringComparison.OrdinalIgnoreCase)))) return false; }
        if (request.Params.TryGetProperty("page", out var page) && page.TryGetInt32(out int pageNumber)) { matched = true; if (frame.Vm.PageCount < pageNumber) return false; }
        if (request.Params.TryGetProperty("waitingForInput", out var waiting)) { matched = true; if (frame.Vm.State == VmState.Waiting != (waiting.ValueKind == JsonValueKind.True)) return false; }
        if (request.Params.TryGetProperty("idle", out var idle)) { matched = true; if ((frame.Vm.State != VmState.Running) != (idle.ValueKind == JsonValueKind.True)) return false; }
        if (request.Params.TryGetProperty("flipDone", out var flipDone)) { matched = true; bool done = frame.Vm.Flip is null || frame.Vm.Flip.Progress(frame.GameTime) >= 1; if (done != (flipDone.ValueKind == JsonValueKind.True)) return false; }
        return matched;
    }

    private ControlIpcResponse Handle(ControlIpcRequest request)
    {
        string method = request.Method;
        if (method is "pause") { setVmPaused(true); return Ok(request, new JsonObject { ["paused"] = true }); }
        if (method is "resume") { setVmPaused(false); return Ok(request, new JsonObject { ["paused"] = false }); }
        if (Paused && method is not ("status" or "scene" or "vars_find" or "vars_get" or "logs" or "screenshot" or "resume" or "step")) return Failure(request, "paused", "The VM is paused by the Agent.");
        if (readOnly() && method is "click" or "move" or "drag" or "key" or "text" or "advance" or "pause" or "resume" or "step" or "var_set" or "var_lock" or "var_unlock" or "cmd" or "snapshot_restore" or "snapshot_save" or "snapshot_delete" or "snapshots_restore" or "snapshots_save" or "snapshots_delete")
            return Failure(request, "read_only", "The Player is in read-only mode.");
        return method switch
        {
            "ping" => Ok(request, new JsonObject { ["ok"] = true }), "status" => Ok(request, Status()), "scene" => Ok(request, Scene()),
            "vars_find" or "vars_get" => Ok(request, Variables(request)), "vars_locks" => Ok(request, Locks()),
            "logs" => Ok(request, Logs(request)), "history" => Ok(request, History()),
            "slots" => Ok(request, Slots(request)), "snapshot_list" or "snapshots_list" => Ok(request, Snapshots("list", request)),
            "snapshot_save" or "snapshot_restore" or "snapshot_delete" or "snapshots_save" or "snapshots_restore" or "snapshots_delete" =>
                Ok(request, Snapshots(method.StartsWith("snapshots_", StringComparison.Ordinal) ? method[10..] : method[9..], request)),
            "screenshot" => Ok(request, Screenshot(request)), "click" or "move" or "drag" or "key" or "text" or "advance" => Input(request),
            "wait" => Ok(request, Status()), "step" => Step(request), "var_set" => VariableSet(request), "cmd" => Command(request),
            "quit" => Quit(request), _ => Failure(request, "method_not_found", "Unknown control method: " + method)
        };
    }

    private bool IsCrossFrameInput(ControlIpcRequest request) => request.Method is "click" or "key" or "drag";
    private void BeginInput(Pending item)
    {
        if (frame is null) { item.Reply.TrySetResult(Failure(item.Request, "failed", "Player is still starting.")); return; }
        frame.Presenter.Build(updateHits: true); Vector2 start = Point(item.Request); Vector2 end = DragEnd(item.Request, start);
        bool right = item.Request.Params.TryGetProperty("button", out var button) && button.GetString()?.Equals("right", StringComparison.OrdinalIgnoreCase) == true;
        int[] keys = [];
        if (item.Request.Method == "key" && item.Request.Params.TryGetProperty("key", out var key))
        {
            if (key.TryGetInt32(out int number)) keys = [number];
            else if (key.ValueKind == JsonValueKind.String && ScenarioKeys.TryGet(key.GetString()!, out var named)) keys = named;
        }
        if (item.Request.Method == "click") frame.Input.Apply(Mouse(start, down: true, rightDown: right), frame.Now);
        else if (item.Request.Method == "drag") frame.Input.Apply(Mouse(start, down: true), frame.Now);
        else frame.Input.Apply(Mouse(start) with { PressedKeys = keys, DownKeys = keys }, frame.Now);
        activeInput = new(item, start, end, keys, right);
    }
    private void CompleteInput()
    {
        if (activeInput is not { } active || frame is null) return;
        if (active.Pending.Request.Method == "click") frame.Input.Apply(Mouse(active.End, up: true, rightUp: active.Right), frame.Now);
        else if (active.Pending.Request.Method == "drag") { frame.Input.Apply(Mouse(active.End), frame.Now); frame.Input.Apply(Mouse(active.End, up: true), frame.Now); }
        else frame.Input.Apply(Mouse(active.End) with { ReleasedKeys = active.Keys }, frame.Now);
        active.Pending.Reply.TrySetResult(Ok(active.Pending.Request, new JsonObject { ["ok"] = true, ["scene"] = Scene() })); activeInput = null;
    }

    private static JsonObject ScenarioControl(LiveMaker.Player.Automation.ScenarioControl control) => new()
    {
        ["Name"] = control.Name,
        ["Phase"] = control.Phase,
        ["InputAvailable"] = control.InputAvailable,
        ["ActiveIndex"] = control.ActiveIndex,
        ["Source"] = control.Source,
        ["Items"] = new JsonArray(control.Items.Select(item => (JsonNode?)new JsonObject
        {
            ["Name"] = item.Name,
            ["Enabled"] = item.Enabled,
            ["Visible"] = item.Visible,
            ["Selected"] = item.Selected,
            ["Active"] = item.Active,
            ["Settled"] = item.Settled,
            ["Leaving"] = item.Leaving,
            ["Source"] = item.Source,
            ["AnimationSource"] = item.AnimationSource,
            ["AnimationFrame"] = item.AnimationFrame,
            ["NormalSource"] = item.NormalSource,
            ["DisabledSource"] = item.DisabledSource
        }).ToArray())
    };

    private JsonObject Status(bool timedOut = false) => new()
    {
        ["timedOut"] = timedOut,
        ["state"] = frame?.Vm.State.ToString() ?? "Starting",
        ["location"] = frame?.Vm.Location?.ToString(),
        ["gameTimeMs"] = frame?.GameTime ?? 0,
        ["waitingForInput"] = frame?.Vm.State == VmState.Waiting,
        ["paused"] = Paused,
        ["readOnly"] = readOnly(),
        ["pid"] = Environment.ProcessId,
        ["title"] = Process.GetCurrentProcess().MainWindowTitle,
        ["width"] = frame?.Window?.LogicalWidth ?? 0,
        ["height"] = frame?.Window?.LogicalHeight ?? 0,
        ["instructionCount"] = frame?.Vm.InstructionCount ?? 0
    };
    private JsonObject Scene()
    {
        if (frame is null) return new JsonObject { ["text"] = new JsonArray(), ["targets"] = new JsonArray() };
        frame.Presenter.Build(updateHits: true);
        var texts = frame.Vm.Scene.DrawOrder().Select(o => o.TextPlayback?.VisibleText).Where(s => !string.IsNullOrEmpty(s)).ToArray();
        var targets = new JsonArray(frame.Presenter.Hits.Select(h => (JsonNode?)new JsonObject
        {
            ["name"] = h.Owner.Name,
            ["type"] = h.Owner.Kind.ToString(),
            ["index"] = h.MenuIndex,
            ["menuItemName"] = h.MenuIndex >= 0 && h.MenuIndex < h.Owner.MenuItems.Count ? h.Owner.MenuItems[h.MenuIndex].Name : null,
            ["enabled"] = frame.Vm.IsInputAvailable(h.Owner),
            ["x"] = h.Bounds.X,
            ["y"] = h.Bounds.Y,
            ["w"] = h.Bounds.Width,
            ["h"] = h.Bounds.Height
        }).ToArray());
        var messages = new JsonArray(frame.Vm.Scene.DrawOrder().Where(o => o.TextPlayback is not null).Select(o => (JsonNode?)new JsonObject
        {
            ["component"] = o.Name,
            ["text"] = o.TextPlayback!.VisibleText,
            ["page"] = o.TextPlayback.PageIndex,
            ["revealing"] = !o.TextPlayback.AtPageBoundary,
            ["boundary"] = o.TextPlayback.AtPageBoundary,
            ["paused"] = o.Get(PropertyType.PR_PAUSED).AsBool()
        }).ToArray());
        return new JsonObject
        {
            ["text"] = new JsonArray(texts.Select(text => (JsonNode?)text).ToArray()),
            ["messages"] = messages,
            ["controls"] = new JsonArray(GameScenarioHost.CaptureControls(frame.Vm).Select(ScenarioControl).ToArray()),
            ["targets"] = targets
        };
    }
    private JsonObject Variables(ControlIpcRequest request)
    {
        var vm = frame?.Vm ?? throw new InvalidOperationException("Player is still starting.");
        var query = request.Params.TryGetProperty("search", out var search) ? search.GetString() ?? "" : "";
        int offset = request.Params.TryGetProperty("offset", out var off) && off.TryGetInt32(out int n) ? n : 0;
        var view = inspector ?? throw new InvalidOperationException("The debug variable session is unavailable.");
        VariablePage page = view.Inspect(new(query, request.Params.TryGetProperty("address", out var address) ? address.GetString() : null, offset));
        return new JsonObject
        {
            ["total"] = page.Total,
            ["offset"] = page.Offset,
            ["rows"] = new JsonArray(page.Rows.Select(r => (JsonNode?)new JsonObject
            {
                ["Address"] = r.Address,
                ["Context"] = r.Context,
                ["Type"] = r.Type,
                ["Value"] = r.Value,
                ["Writable"] = r.Writable,
                ["Expandable"] = r.Expandable
            }).ToArray())
        };
    }
    private ControlIpcResponse VariableSet(ControlIpcRequest request)
    {
        var vm = frame?.Vm ?? throw new InvalidOperationException("Player is still starting."); string address = request.Params.GetProperty("address").GetString()!;
        JsonElement valueNode = request.Params.GetProperty("value"); string value = valueNode.ValueKind == JsonValueKind.String ? valueNode.GetString() ?? "" : valueNode.GetRawText();
        string result = (inspector ?? throw new InvalidOperationException("The debug variable session is unavailable.")).Set(address, value);
        return Ok(request, new JsonObject { ["address"] = address, ["value"] = value, ["result"] = result });
    }
    private JsonObject Locks() => new()
    {
        ["locks"] = new JsonArray((inspector ?? throw new InvalidOperationException("The debug variable session is unavailable.")).CaptureLocks().Select(lockInfo => (JsonNode?)new JsonObject
        {
            ["Address"] = lockInfo.Address,
            ["Context"] = lockInfo.Context,
            ["type"] = lockInfo.Value.Type.ToString(),
            ["value"] = lockInfo.Value.Text
        }).ToArray())
    };
    private JsonObject Logs(ControlIpcRequest request)
    {
        LogLevel? level = request.Params.TryGetProperty("level", out var levelNode) && Enum.TryParse<LogLevel>(levelNode.GetString(), true, out var parsedLevel) ? parsedLevel : null;
        LogSource? source = request.Params.TryGetProperty("source", out var sourceNode) && Enum.TryParse<LogSource>(sourceNode.GetString(), true, out var parsedSource) ? parsedSource : null;
        int limit = request.Params.TryGetProperty("limit", out var limitNode) && limitNode.TryGetInt32(out int requested) ? requested : 100;
        return new JsonObject
        {
            ["entries"] = new JsonArray(log.Recent(limit, level, source).Select(line => (JsonNode?)new JsonObject
            {
                ["Sequence"] = line.Sequence,
                ["Time"] = line.Time,
                ["level"] = line.Level.ToString(),
                ["source"] = line.Source.ToString(),
                ["Message"] = line.Message
            }).ToArray())
        };
    }
    private JsonObject History() => new()
    {
        ["entries"] = new JsonArray((frame?.Vm.History ?? []).Select(entry => (JsonNode?)new JsonObject
        {
            ["Group"] = entry.Group,
            ["Text"] = entry.Text,
            ["Script"] = entry.Script,
            ["Command"] = entry.Command,
            ["Page"] = entry.Page,
            ["Timestamp"] = entry.Timestamp
        }).ToArray())
    };
    private JsonObject Slots(ControlIpcRequest request)
    {
        var vm = frame?.Vm ?? throw new InvalidOperationException("Player is still starting."); int max = request.Params.TryGetProperty("maxSlot", out var maxNode) && maxNode.TryGetInt32(out int requested) ? Math.Clamp(requested, 1, 10000) : 100;
        var slots = Enumerable.Range(0, max).Select(slot => (slot, Caption: vm.GetSaveCaption(slot))).Where(item => item.Caption.Length > 0).Select(item => new { slot = item.slot, title = item.Caption }).ToArray();
        return new JsonObject
        {
            ["slots"] = new JsonArray(slots.Select(slot => (JsonNode?)new JsonObject { ["slot"] = slot.slot, ["title"] = slot.title }).ToArray())
        };
    }
    private JsonObject Snapshots(string operation, ControlIpcRequest request)
    {
        if (snapshots is null) return new JsonObject { ["success"] = false, ["message"] = "Session snapshots are unavailable." };
        string? id = request.Params.TryGetProperty("id", out var idNode) ? idNode.GetString() : null;
        if (operation == "list") return new JsonObject
        {
            ["snapshots"] = new JsonArray(snapshots.Rows().GetAwaiter().GetResult().Select(row => (JsonNode?)new JsonObject
            {
                ["Id"] = row.Id,
                ["Saved"] = row.Saved,
                ["Text"] = row.Text,
                ["reason"] = row.Reason?.ToString()
            }).ToArray())
        };
        DebugReply reply = snapshots.Execute(operation, id, ConsoleLocale.Create(), false).GetAwaiter().GetResult();
        return new JsonObject { ["success"] = reply.Success, ["message"] = reply.Text };
    }
    private JsonObject Screenshot(ControlIpcRequest request)
    {
        if (renderer is null) throw new InvalidOperationException("Player is still starting.");
        var image = renderer.Capture();
        if (request.Params.TryGetProperty("maxWidth", out var maxWidthNode) && maxWidthNode.TryGetInt32(out int maxWidth) && maxWidth > 0 && image.Width > maxWidth)
            image = Resize(image, maxWidth);
        using var stream = new MemoryStream(); StandardImageCodec.WritePng(image, stream);
        string base64 = Convert.ToBase64String(stream.ToArray());
        if (request.Params.TryGetProperty("path", out var path) && path.GetString() is { Length: > 0 } file) File.WriteAllBytes(file, stream.ToArray());
        return new JsonObject { ["mimeType"] = "image/png", ["base64"] = base64, ["width"] = image.Width, ["height"] = image.Height };
    }
    private static RgbaImage Resize(RgbaImage source, int width)
    {
        int height = Math.Max(1, (int)Math.Round(source.Height * (double)width / source.Width)); byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        { int sx = Math.Min(source.Width - 1, x * source.Width / width), sy = Math.Min(source.Height - 1, y * source.Height / height); source.Pixels.AsSpan((sy * source.Width + sx) * 4, 4).CopyTo(pixels.AsSpan((y * width + x) * 4, 4)); }
        return new(width, height, pixels);
    }
    private ControlIpcResponse Input(ControlIpcRequest request)
    {
        if (frame is null) throw new InvalidOperationException("Player is still starting.");
        frame.Presenter.Build(updateHits: true); Vector2 point = Point(request); string action = request.Method;
        if (action == "advance") frame.Input.AutoClick();
        else if (action == "click") { frame.Input.Apply(Mouse(point, down: true), frame.Now); frame.Input.Apply(Mouse(point, up: true), frame.Now); }
        else if (action == "move") frame.Input.Apply(Mouse(point), frame.Now);
        else if (action == "text") frame.Input.Apply(Mouse(point) with { Text = request.Params.GetProperty("text").GetString() ?? "" }, frame.Now);
        else if (action == "key")
        {
            int key = request.Params.TryGetProperty("key", out var keyNode) && keyNode.TryGetInt32(out int value) ? value :
                keyNode.ValueKind == JsonValueKind.String && ScenarioKeys.TryGet(keyNode.GetString()!, out var keys) ? keys[0] : 13;
            frame.Input.Apply(Mouse(point) with { PressedKeys = [key], DownKeys = [key] }, frame.Now); frame.Input.Apply(Mouse(point) with { ReleasedKeys = [key] }, frame.Now);
        }
        else if (action == "drag") { frame.Input.Apply(Mouse(point, down: true), frame.Now); frame.Input.Apply(Mouse(point) with { LeftReleased = true }, frame.Now); }
        return Ok(request, new JsonObject { ["ok"] = true, ["scene"] = Scene() });
    }
    private ControlIpcResponse Step(ControlIpcRequest request)
    {
        int frames = request.Params.TryGetProperty("frames", out var frameNode) ? frameNode.GetInt32() : 1;
        stepVm(frames);
        return Ok(request, new JsonObject { ["paused"] = false, ["stepped"] = frames });
    }
    private ControlIpcResponse Command(ControlIpcRequest request) => command?.Invoke(request.Params.GetProperty("command").GetString() ?? "") is { } reply
        ? (reply.Success ? Ok(request, new JsonObject { ["reply"] = reply.Text }) : Failure(request, "failed", reply.Text))
        : Failure(request, "unavailable", "The console command port is unavailable.");
    private ControlIpcResponse Quit(ControlIpcRequest request) { if (frame is not null) frame.Stop = true; return Ok(request, new JsonObject { ["quitting"] = true }); }
    private Vector2 Point(ControlIpcRequest request)
    {
        if (request.Params.TryGetProperty("x", out var x) && request.Params.TryGetProperty("y", out var y)) return new(x.GetSingle(), y.GetSingle());
        if (request.Params.TryGetProperty("target", out var target))
        {
            string name = target.GetString() ?? ""; int? index = request.Params.TryGetProperty("index", out var indexNode) && indexNode.TryGetInt32(out int parsed) ? parsed : null;
            string? prefix = request.Params.TryGetProperty("prefix", out var prefixNode) ? prefixNode.GetString() : null;
            var hit = frame!.Presenter.Hits.LastOrDefault(h =>
                (h.Owner.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || h.MenuIndex >= 0 && h.MenuIndex < h.Owner.MenuItems.Count &&
                    (h.Owner.MenuItems[h.MenuIndex].Name.Equals(name, StringComparison.OrdinalIgnoreCase) || prefix is not null && h.Owner.MenuItems[h.MenuIndex].Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ||
                 name.Length == 0 && (index.HasValue && h.MenuIndex == index.Value || prefix is not null && h.MenuIndex >= 0 && h.MenuIndex < h.Owner.MenuItems.Count &&
                    h.Owner.MenuItems[h.MenuIndex].Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) &&
                (!index.HasValue || h.MenuIndex == index.Value));
            if (hit is not null) return new(hit.Bounds.X + hit.Bounds.Width / 2, hit.Bounds.Y + hit.Bounds.Height / 2);
            throw new InvalidOperationException("Target not found: " + name);
        }
        return new(frame?.Vm.Input.MouseX ?? 0, frame?.Vm.Input.MouseY ?? 0);
    }
    private Vector2 DragEnd(ControlIpcRequest request, Vector2 start)
    {
        if (request.Params.TryGetProperty("toX", out var toX) && request.Params.TryGetProperty("toY", out var toY)) return new(toX.GetSingle(), toY.GetSingle());
        if (request.Params.TryGetProperty("fraction", out var fractionNode) && fractionNode.TryGetDouble(out double fraction) && frame is not null)
        {
            var hit = frame.Presenter.Hits.LastOrDefault(h => h.Contains(start)); fraction = Math.Clamp(fraction, 0, 1);
            if (hit?.Track is { } track) return hit.Owner.Get(PropertyType.PR_ORIENTATION).AsInt() == 1
                ? new(track.X + track.Width / 2, track.Y + hit.ThumbLength / 2 + (track.Height - hit.ThumbLength) * (float)fraction)
                : new(track.X + hit.ThumbLength / 2 + (track.Width - hit.ThumbLength) * (float)fraction, track.Y + track.Height / 2);
        }
        return start;
    }
    private static PlayerInput Mouse(Vector2 point, bool down = false, bool up = false, bool rightDown = false, bool rightUp = false) =>
        new(point, true, down && !rightDown, up && !rightUp, down && rightDown, 0, [], [], [], "", "", 0, rightDown, rightUp);
    private static ControlIpcResponse Ok(ControlIpcRequest request, JsonObject result) => new(request.Jsonrpc, request.Id, ControlJson.ToElement(result));
    private static ControlIpcResponse Failure(ControlIpcRequest request, string code, string message) => new(request.Jsonrpc, request.Id, Error: new(code, message));
}
