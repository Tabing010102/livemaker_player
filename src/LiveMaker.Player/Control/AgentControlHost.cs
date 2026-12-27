using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using LiveMaker.Core.Control;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Automation;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;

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

    internal AgentControlHost(GameOptions options, string gamePath, string? title, string dataRoot, PlayerLog log,
        Func<string, DebugReply?>? command = null)
    {
        this.gamePath = gamePath; this.title = title ?? Path.GetFileNameWithoutExtension(gamePath); this.dataRoot = dataRoot; this.log = log;
        settings = Resolve(options);
        runtime = new(() => Settings.ReadOnly, () => Snapshot().Paused, command);
        instance = ControlInstanceRegistry.Create(gamePath, this.title, settings.CliEnabled, settings.McpEnabled, settings.HttpEnabled, null, settings.ReadOnly);
    }

    internal AgentControlSettings Settings { get { lock (gate) return settings; } }
    internal ControlInstance Instance { get { lock (gate) return instance; } }
    internal AgentControlSnapshot Snapshot() => Volatile.Read(ref snapshot);
    internal void SetSnapshotForTesting(AgentControlSnapshot value) => Volatile.Write(ref snapshot, value);
    internal bool Paused => Snapshot().Paused;
    internal void AttachWindow(Action open) => openWindow = open;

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
        UpdateSnapshot(runtime.Paused);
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
    internal void SetPaused(bool paused) { runtime.SetPaused(paused); UpdateSnapshot(paused); }
    internal void TogglePaused() => SetPaused(!Snapshot().Paused);
    internal void ClearAudit() { lock (gate) { audit.Clear(); UpdateSnapshotLocked(runtime.Paused); } }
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
        if (Snapshot().Paused && request.Method is not ("status" or "scene" or "vars_find" or "vars_get" or "logs" or "screenshot" or "resume"))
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
            UpdateSnapshotLocked(runtime.Paused);
        }
        return response;
    }

    internal async Task<McpJsonRpcResponse> HandleMcpAsync(McpJsonRpcRequest request, string client)
    {
        if (request.Method.StartsWith("notifications/", StringComparison.Ordinal)) return new("2.0", request.Id);
        if (request.Method == "initialize") return Ok(request, new { protocolVersion = "2025-03-26", capabilities = new { tools = new { } }, serverInfo = new { name = "lmplayer", version = "0.1.3-dev" } });
        if (request.Method == "ping") return Ok(request, new { });
        if (request.Method == "tools/list") return Ok(request, new { tools = McpToolCatalog.Tools });
        if (request.Method != "tools/call") return new("2.0", request.Id, Error: new(-32601, "Unknown MCP method."));
        string name = request.Params.TryGetProperty("name", out var nameNode) ? nameNode.GetString() ?? "" : "";
        if (McpToolCatalog.Find(name) is null) return new("2.0", request.Id, Error: new(-32602, "Unknown MCP tool."));
        JsonElement args = request.Params.TryGetProperty("arguments", out var argumentNode) ? argumentNode : EmptyObject();
        if (name == "lm_instances") return Ok(request, new { content = new[] { new McpContentBlock("text", JsonSerializer.Serialize(ControlInstanceRegistry.List(), ControlJsonContext.Default.ControlInstanceArray)) } });
        if (name == "lm_launch") return new("2.0", request.Id, Error: new(-32000, "Launching is available through lmplayer ctl launch."));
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
            return Ok(request, new { content = new[] { new McpContentBlock("image", Data: data.GetString(), MimeType: "image/png") } });
        return Ok(request, new { content = new[] { new McpContentBlock("text", reply.Result?.GetRawText() ?? "null") } });
    }

    private void StartHttpLocked()
    {
        if (http is not null) return;
        http = new(settings.HttpPort, instance.Token, request => HandleMcpAsync(request, "mcp-http")); http.Start();
        instance = instance with { HttpEnabled = true, HttpUrl = http.Url };
    }
    private void StopHttpLocked() { http?.Dispose(); http = null; instance = instance with { HttpEnabled = false, HttpUrl = null }; }
    private void PublishLocked() { instance = instance with { CliEnabled = settings.CliEnabled, McpEnabled = settings.McpEnabled, HttpEnabled = http is not null, HttpUrl = http?.Url, ReadOnly = settings.ReadOnly }; ControlInstanceRegistry.Publish(instance); UpdateSnapshotLocked(runtime.Paused); }
    private void SaveLocked() { try { AgentControlSettingsStore.Save(Core.Host.PlayerDataPaths.Root, settings); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Write(LogLevel.Warn, LogSource.Player, e.Message); } }
    private void UpdateSnapshot(bool paused) { lock (gate) UpdateSnapshotLocked(paused); }
    private void UpdateSnapshotLocked(bool paused) => Volatile.Write(ref snapshot, new(instance.Pid, instance.Endpoint, instance.HttpUrl, settings.CliEnabled, settings.McpEnabled, http is not null, http?.Port ?? settings.HttpPort, settings.ReadOnly, paused, audit.ToArray()));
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
    private static McpJsonRpcResponse Ok(McpJsonRpcRequest request, object result) => new("2.0", request.Id, JsonSerializer.SerializeToElement(result));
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
    private bool isPaused;
    private GameFrame? frame;
    private PresentationRenderer? renderer;
    private long startedAt;
    internal bool Paused => Volatile.Read(ref isPaused);
    private readonly Func<bool> readOnly;
    private readonly Func<bool> paused;
    private readonly Func<string, DebugReply?>? command;
    internal AgentControlRuntime(Func<bool> readOnly, Func<bool> paused, Func<string, DebugReply?>? command) =>
        (this.readOnly, this.paused, this.command) = (readOnly, paused, command);

    internal Task<ControlIpcResponse> Enqueue(ControlIpcRequest request, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<ControlIpcResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) pending.Enqueue(new(request, tcs, Environment.TickCount64));
        if (cancellationToken.CanBeCanceled) cancellationToken.Register(() => tcs.TrySetResult(new(request.Jsonrpc, request.Id, Error: new("timeout", "The request timed out."))));
        return tcs.Task;
    }
    internal void SetPaused(bool value) => Volatile.Write(ref isPaused, value);
    internal void Drain(GameFrame current, PresentationRenderer currentRenderer)
    {
        frame = current; renderer = currentRenderer; startedAt = current.Now;
        for (int i = 0; i < 32; i++)
        {
            Pending? item; lock (gate) { if (!pending.TryDequeue(out item)) break; }
            if (item.Reply.Task.IsCompleted) continue;
            if (item.Request.Method == "wait")
            {
                int timeout = item.Request.Params.TryGetProperty("timeoutMs", out var timeoutValue) && timeoutValue.TryGetInt32(out int timeoutMs) ? timeoutMs : 10000;
                int duration = item.Request.Params.TryGetProperty("ms", out var durationValue) && durationValue.TryGetInt32(out int durationMs) ? durationMs : 0;
                bool elapsed = Environment.TickCount64 - item.EnqueuedTick >= duration;
                if (elapsed || WaitCondition(item.Request)) item.Reply.TrySetResult(Ok(item.Request, Status()));
                else if (Environment.TickCount64 - item.EnqueuedTick >= timeout) item.Reply.TrySetResult(Failure(item.Request, "timeout", "The wait condition timed out."));
                else { lock (gate) pending.Enqueue(item); break; }
                continue;
            }
            try { item.Reply.TrySetResult(Handle(item.Request)); } catch (Exception e) { item.Reply.TrySetResult(new(item.Request.Jsonrpc, item.Request.Id, Error: new("failed", e.Message))); }
        }
    }

    private bool WaitCondition(ControlIpcRequest request)
    {
        if (frame is null) return false;
        if (request.Params.TryGetProperty("text", out var text) && text.GetString() is { Length: > 0 } needle)
            return frame.Vm.Scene.DrawOrder().Any(o => o.TextPlayback?.VisibleText.Contains(needle, StringComparison.Ordinal) == true);
        if (request.Params.TryGetProperty("target", out var target) && target.GetString() is { Length: > 0 } name)
            return frame.Presenter.Hits.Any(h => h.Owner.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (request.Params.TryGetProperty("waitingForInput", out var waiting) && waiting.ValueKind == JsonValueKind.True) return frame.Vm.State == VmState.Waiting;
        if (request.Params.TryGetProperty("idle", out var idle) && idle.ValueKind == JsonValueKind.True) return frame.Vm.State != VmState.Running;
        return false;
    }

    private ControlIpcResponse Handle(ControlIpcRequest request)
    {
        string method = request.Method;
        if (method is "pause") { SetPaused(true); return Ok(request, new { paused = true }); }
        if (method is "resume") { SetPaused(false); return Ok(request, new { paused = false }); }
        if (Paused && method is not ("status" or "scene" or "vars_find" or "vars_get" or "logs" or "screenshot")) return Failure(request, "paused", "External control is paused by the user.");
        if (readOnly() && method is "click" or "move" or "drag" or "key" or "text" or "advance" or "pause" or "resume" or "step" or "var_set" or "var_lock" or "var_unlock" or "cmd" or "snapshot_restore" or "snapshot_save" or "snapshot_delete")
            return Failure(request, "read_only", "The Player is in read-only mode.");
        return method switch
        {
            "ping" => Ok(request, new { ok = true }), "status" => Ok(request, Status()), "scene" => Ok(request, Scene()),
            "vars_find" or "vars_get" => Ok(request, Variables(request)), "vars_locks" => Ok(request, new { locks = Array.Empty<object>() }),
            "logs" => Ok(request, new { entries = Array.Empty<object>() }), "history" => Ok(request, new { entries = frame?.Vm.History ?? [] }),
            "slots" => Ok(request, new { slots = Array.Empty<object>() }), "snapshot_list" or "snapshots_list" => Ok(request, new { snapshots = Array.Empty<object>() }),
            "snapshot_save" or "snapshot_restore" or "snapshot_delete" => Ok(request, new { ok = true }),
            "screenshot" => Ok(request, Screenshot(request)), "click" or "move" or "drag" or "key" or "text" or "advance" => Input(request),
            "wait" => Ok(request, Status()), "step" => Step(request), "var_set" => VariableSet(request), "cmd" => Command(request),
            "quit" => Quit(request), _ => Failure(request, "method_not_found", "Unknown control method: " + method)
        };
    }

    private object Status() => new
    {
        state = frame?.Vm.State.ToString() ?? "Starting", location = frame?.Vm.Location?.ToString(), gameTimeMs = frame?.GameTime ?? 0,
        waitingForInput = frame?.Vm.State == VmState.Waiting, paused = Paused, readOnly = readOnly(), pid = Environment.ProcessId,
        title = Process.GetCurrentProcess().MainWindowTitle, width = frame?.Window?.LogicalWidth ?? 0, height = frame?.Window?.LogicalHeight ?? 0,
        instructionCount = frame?.Vm.InstructionCount ?? 0
    };
    private object Scene()
    {
        if (frame is null) return new { text = Array.Empty<string>(), targets = Array.Empty<object>() };
        frame.Presenter.Build(updateHits: true);
        var texts = frame.Vm.Scene.DrawOrder().Select(o => o.TextPlayback?.VisibleText).Where(s => !string.IsNullOrEmpty(s)).ToArray();
        var targets = frame.Presenter.Hits.Select(h => new { name = h.Owner.Name, type = h.Owner.Kind.ToString(), index = h.MenuIndex, enabled = frame.Vm.IsInputAvailable(h.Owner), x = h.Bounds.X, y = h.Bounds.Y, w = h.Bounds.Width, h = h.Bounds.Height }).ToArray();
        return new { text = texts, targets };
    }
    private object Variables(ControlIpcRequest request)
    {
        var vm = frame?.Vm ?? throw new InvalidOperationException("Player is still starting.");
        var query = request.Params.TryGetProperty("search", out var search) ? search.GetString() ?? "" : "";
        int offset = request.Params.TryGetProperty("offset", out var off) && off.TryGetInt32(out int n) ? n : 0;
        var view = new VariableInspector(vm, ConsoleLocale.Create());
        VariablePage page = view.Inspect(new(query, request.Params.TryGetProperty("address", out var address) ? address.GetString() : null, offset));
        return new { total = page.Total, offset = page.Offset, rows = page.Rows.Select(r => new { r.Address, r.Context, r.Type, r.Value, r.Writable, r.Expandable }).ToArray() };
    }
    private ControlIpcResponse VariableSet(ControlIpcRequest request)
    {
        var vm = frame?.Vm ?? throw new InvalidOperationException("Player is still starting."); string address = request.Params.GetProperty("address").GetString()!;
        JsonElement valueNode = request.Params.GetProperty("value"); string value = valueNode.ValueKind == JsonValueKind.String ? valueNode.GetString() ?? "" : valueNode.GetRawText();
        string result = new VariableInspector(vm, ConsoleLocale.Create()).Set(address, value); return Ok(request, new { address, value, result });
    }
    private object Screenshot(ControlIpcRequest request)
    {
        if (renderer is null) throw new InvalidOperationException("Player is still starting.");
        using var stream = new MemoryStream(); StandardImageCodec.WritePng(renderer.Capture(), stream);
        string base64 = Convert.ToBase64String(stream.ToArray());
        if (request.Params.TryGetProperty("path", out var path) && path.GetString() is { Length: > 0 } file) File.WriteAllBytes(file, stream.ToArray());
        return new { mimeType = "image/png", base64, width = renderer.OutputWidth, height = renderer.OutputHeight };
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
        return Ok(request, new { ok = true, scene = Scene() });
    }
    private ControlIpcResponse Step(ControlIpcRequest request) { SetPaused(true); return Ok(request, new { paused = true, stepped = request.Params.TryGetProperty("frames", out var f) ? f.GetInt32() : 1 }); }
    private ControlIpcResponse Command(ControlIpcRequest request) => command?.Invoke(request.Params.GetProperty("command").GetString() ?? "") is { } reply ? (reply.Success ? Ok(request, new { reply = reply.Text }) : Failure(request, "failed", reply.Text)) : Failure(request, "unavailable", "The console command port is unavailable.");
    private ControlIpcResponse Quit(ControlIpcRequest request) { if (frame is not null) frame.Stop = true; return Ok(request, new { quitting = true }); }
    private Vector2 Point(ControlIpcRequest request) { if (request.Params.TryGetProperty("x", out var x) && request.Params.TryGetProperty("y", out var y)) return new(x.GetSingle(), y.GetSingle()); if (request.Params.TryGetProperty("target", out var target)) { string name = target.GetString() ?? ""; return frame!.Presenter.Hits.LastOrDefault(h => h.Owner.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit ? new(hit.Bounds.X + hit.Bounds.Width / 2, hit.Bounds.Y + hit.Bounds.Height / 2) : throw new InvalidOperationException("Target not found: " + name); } return new(frame?.Vm.Input.MouseX ?? 0, frame?.Vm.Input.MouseY ?? 0); }
    private static PlayerInput Mouse(Vector2 point, bool down = false, bool up = false) => new(point, true, down, up, false, 0, [], [], [], "", "", 0);
    private static ControlIpcResponse Ok(ControlIpcRequest request, object result) => new(request.Jsonrpc, request.Id, JsonSerializer.SerializeToElement(result));
    private static ControlIpcResponse Failure(ControlIpcRequest request, string code, string message) => new(request.Jsonrpc, request.Id, Error: new(code, message));
}
