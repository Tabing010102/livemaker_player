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
    int HttpPort, bool ReadOnly, bool Paused, IReadOnlyList<AgentRequestLog> Requests, long AuditSequence = 0)
{
    public static AgentControlSnapshot Empty { get; } = new(Environment.ProcessId, "", null, false, false, false, 0, false, false, [], 0);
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
    private long auditSequence;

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
    internal ControlVariableRow InspectVariableForTesting(string address) => runtime.InspectVariableForTesting(address);
    internal bool Paused => Snapshot().Paused;
    internal bool VmPausedByAgent => Volatile.Read(ref vmPausedByAgent);
    internal void AttachWindow(Action open) => openWindow = open;
    internal void AttachSession(DebugSession session, SnapshotCommands? snapshots) => runtime.AttachSession(() => session.Variables, snapshots, session.CommandQueue);
    internal void ResetSession()
    {
        stepFrames = 0; SetVmPaused(false);
        runtime.ResetSession();
    }

    internal void Start()
    {
        lock (gate)
        {
            EnsureIpcLocked();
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

    internal string ExecuteConsole(string[] args, ConsoleLocale ui)
    {
        if (args.Length == 0)
        {
            if (openWindow is null) throw new FormatException(ui.Format(UiText.Unavailable, "agent"));
            openWindow.Invoke();
            return ui[UiText.AgentOpened];
        }
        if (args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length != 1) throw ConsoleHelp.Find("agent")!.Invalid(ui);
            return SnapshotLine(ui);
        }
        if (args.Length < 2 || args.Length > 3) throw ConsoleHelp.Find("agent")!.Invalid(ui);
        bool enabled = args[1].Equals("on", StringComparison.OrdinalIgnoreCase);
        if (!enabled && !args[1].Equals("off", StringComparison.OrdinalIgnoreCase)) throw new FormatException(ui[UiText.AgentExpectedOnOff]);
        string setting = args[0].ToLowerInvariant();
        if (setting != "http" && args.Length != 2) throw ConsoleHelp.Find("agent")!.Invalid(ui);
        switch (setting)
        {
            case "cli": SetCli(enabled); break;
            case "mcp": SetMcp(enabled); break;
            case "http":
                int port = args.Length > 2 ? ParsePort(args[2], ui) : Settings.HttpPort;
                if (enabled && !Snapshot().McpEnabled) throw new InvalidOperationException(ui[UiText.AgentEnableMcpFirst]);
                SetHttp(enabled, port); break;
            case "readonly": SetReadOnly(enabled); break;
            default: throw new FormatException(ui.Format(UiText.AgentUnknownSetting, args[0]));
        }
        return SnapshotLine(ui);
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
            if (enabled) { EnsureIpcLocked(); StartHttpLocked(); }
            PublishLocked(); SaveLocked();
            if (!settings.CliEnabled && !settings.McpEnabled) StopIpcLocked();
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
            if (settings.CliEnabled || settings.McpEnabled) EnsureIpcLocked();
            if (settings.McpEnabled && settings.HttpEnabled) StartHttpLocked(); PublishLocked(); SaveLocked();
            if (!settings.CliEnabled && !settings.McpEnabled) StopIpcLocked();
        }
    }

    internal Task<ControlIpcResponse> HandleIpcAsync(ControlIpcRequest request, CancellationToken cancellationToken)
    {
        string source = request.Client switch { "mcp-stdio" => "MCP-stdio", "mcp-http" => "MCP-HTTP", _ => "CLI" };
        var current = Settings;
        if (request.Client == "cli" && !current.CliEnabled) return Task.FromResult(Failure(request, "disabled", "CLI control is disabled."));
        if (request.Client.StartsWith("mcp", StringComparison.Ordinal) && !current.McpEnabled)
            return Task.FromResult(Failure(request, "disabled", "MCP is disabled. Enable it in Agent control or launch with --mcp."));
        if (controlSuspended && request.Method is not ("ping" or "status" or "scene" or "vars_find" or "vars_get" or "vars_locks" or "logs" or "history" or "slots" or "snapshot_list" or "snapshots_list" or "screenshot" or "resume"))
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
        string result = response.Error is null ? "ok" : response.Error.Code switch
        {
            "read_only" => "read_only", "paused" => "paused", "timeout" => "timeout",
            "invalid_params" => "invalid_params", "not_found" => "not_found", _ => "failed: " + Short(response.Error.Message, 120)
        };
        lock (gate)
        {
            if (audit.Count == 200) audit.Dequeue();
            audit.Enqueue(new(DateTimeOffset.Now, source, AuditAction(request), timer.Elapsed.TotalMilliseconds, result));
            auditSequence++;
            UpdateSnapshotLocked(controlSuspended);
        }
        return response;
    }

    internal async Task<McpJsonRpcResponse> HandleMcpAsync(McpJsonRpcRequest request, string client)
    {
        return await McpRouter.RouteAsync(request, new(
            Instances: () => Task.FromResult(new JsonObject { ["instances"] = JsonSerializer.SerializeToNode(ControlInstanceRegistry.List(), ControlJsonContext.Default.ControlInstanceArray) }),
            Launch: LaunchMcpAsync,
            Control: (method, args) =>
            {
                long id = request.Id.ValueKind == JsonValueKind.Number && request.Id.TryGetInt64(out long parsed) ? parsed : Environment.TickCount64;
                return HandleIpcAsync(new ControlIpcRequest("2.0", id, instance.Token, client, method, args), CancellationToken.None);
            })).ConfigureAwait(false) ?? new("2.0", request.Id);
    }

    private static async Task<JsonObject> LaunchMcpAsync(JsonElement args)
    {
        string game = args.GetProperty("game").GetString()!;
        bool hidden = args.TryGetProperty("hidden", out var hiddenNode) && hiddenNode.ValueKind == JsonValueKind.True;
        bool readOnly = args.TryGetProperty("readonly", out var readOnlyNode) && readOnlyNode.ValueKind == JsonValueKind.True;
        bool http = args.TryGetProperty("mcpHttp", out var httpNode) && httpNode.ValueKind == JsonValueKind.True;
        int port = args.TryGetProperty("mcpHttpPort", out var portNode) && portNode.TryGetInt32(out int parsedPort) ? parsedPort : 0;
        int timeout = args.TryGetProperty("timeoutMs", out var timeoutNode) && timeoutNode.TryGetInt32(out int parsedTimeout) ? parsedTimeout : 10000;
        if (http && port is not 0 and < 1024 or > 65535) throw new FormatException("MCP HTTP port must be 0 (auto) or 1024–65535.");
        string path = Environment.ProcessPath ?? throw new InvalidOperationException("Player path is unavailable.");
        var psi = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = hidden };
        psi.ArgumentList.Add(Path.GetFullPath(game)); psi.ArgumentList.Add("--control"); psi.ArgumentList.Add("--mcp");
        if (hidden) psi.ArgumentList.Add("--hidden");
        if (readOnly) psi.ArgumentList.Add("--control-readonly");
        if (http) { psi.ArgumentList.Add("--mcp-http"); psi.ArgumentList.Add("--mcp-http-port"); psi.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture)); }
        using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start the Player.");
        long deadline = Environment.TickCount64 + Math.Max(1, timeout);
        ControlInstance? launched = null;
        while (launched is null && Environment.TickCount64 < deadline)
        {
            if (process.HasExited) throw new InvalidOperationException($"LiveMaker.Player exited before publishing its endpoint (exit code {process.ExitCode}).");
            launched = ControlInstanceRegistry.List().FirstOrDefault(item => item.Pid == process.Id);
            if (launched is null) await Task.Delay(25).ConfigureAwait(false);
        }
        if (launched is null) throw new TimeoutException("Timed out waiting for the launched Player.");
        return new() { ["instance"] = JsonSerializer.SerializeToNode(launched, ControlJsonContext.Default.ControlInstance) };
    }

    private static string AuditAction(ControlIpcRequest request)
    {
        string summary = request.Method switch
        {
            "vars_get" or "var_set" or "var_lock" or "var_unlock" => request.Params.TryGetProperty("address", out var address) && address.ValueKind == JsonValueKind.String
                ? request.Method + " " + address.GetString() : request.Method,
            "vars_find" => request.Params.TryGetProperty("search", out var search) && search.ValueKind == JsonValueKind.String
                ? request.Method + " " + search.GetString() : request.Method,
            "click" or "move" or "drag" => request.Params.TryGetProperty("target", out var target) && target.ValueKind == JsonValueKind.String
                ? request.Method + " " + target.GetString() : request.Method,
            "cmd" => request.Params.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String
                ? request.Method + " " + command.GetString() : request.Method,
            "key" => request.Params.TryGetProperty("key", out var key) ? request.Method + " " + key.GetRawText() : request.Method,
            _ => request.Method
        };
        return Short(summary, 120);
    }

    private static string Short(string value, int length) => value.Length <= length ? value : value[..Math.Max(0, length - 1)] + "…";

    internal string StdioConfiguration()
    {
        string command = FindCliPath() ?? "lmplayer";
        return AgentControlJson.StdioConfiguration(command, Snapshot().Pid);
    }

    internal string HttpConfiguration() => AgentControlJson.HttpConfiguration(Snapshot().HttpUrl ?? "", instance.Token);

    private static string? FindCliPath()
    {
        string[] candidates = [
            Path.Combine(AppContext.BaseDirectory, "lmplayer.exe"), Path.Combine(AppContext.BaseDirectory, "lmplayer"),
            Path.Combine(AppContext.BaseDirectory, "tools", "lmplayer.exe"), Path.Combine(AppContext.BaseDirectory, "tools", "lmplayer")];
        return candidates.FirstOrDefault(File.Exists);
    }

    private void StartHttpLocked()
    {
        if (http is not null) return;
        http = new(settings.HttpPort, instance.Token, request => HandleMcpAsync(request, "mcp-http")); http.Start();
        instance = instance with { HttpEnabled = true, HttpUrl = http.Url };
    }
    private void StopHttpLocked() { http?.Dispose(); http = null; instance = instance with { HttpEnabled = false, HttpUrl = null }; }
    private void EnsureIpcLocked()
    {
        if (ipc is not null) return;
        ipc = new(instance.Endpoint, instance.Token, HandleIpcAsync); ipc.Start();
    }
    private void StopIpcLocked()
    {
        if (ipc is null) return;
        ipc.DisposeAsync().AsTask().GetAwaiter().GetResult(); ipc = null; ControlInstanceRegistry.Remove(instance.Pid);
    }
    private void PublishLocked()
    {
        instance = instance with { CliEnabled = settings.CliEnabled, McpEnabled = settings.McpEnabled, HttpEnabled = http is not null, HttpUrl = http?.Url, ReadOnly = settings.ReadOnly };
        if (settings.CliEnabled || settings.McpEnabled || http is not null) ControlInstanceRegistry.Publish(instance);
        else ControlInstanceRegistry.Remove(instance.Pid);
        UpdateSnapshotLocked(controlSuspended);
    }
    private void SaveLocked() { try { AgentControlSettingsStore.Save(Core.Host.PlayerDataPaths.Root, settings); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Write(LogLevel.Warn, LogSource.Player, e.Message); } }
    private void UpdateSnapshot(bool paused) { lock (gate) UpdateSnapshotLocked(paused); }
    private void UpdateSnapshotLocked(bool paused) => Volatile.Write(ref snapshot, new(instance.Pid, instance.Endpoint, instance.HttpUrl, settings.CliEnabled, settings.McpEnabled, http is not null, http?.Port ?? settings.HttpPort, settings.ReadOnly, paused, audit.ToArray(), auditSequence));
    private void SetVmPaused(bool value) { Volatile.Write(ref vmPausedByAgent, value); }
    private void StepVm(int frames)
    {
        // The request is drained before the paused frame's VM stage. Keep that
        // boundary and run the requested number of complete following frames.
        int boundary = vmPausedByAgent ? 1 : 0;
        Interlocked.Exchange(ref stepFrames, Math.Max(1, frames) + boundary);
        SetVmPaused(false);
    }
    private string SnapshotLine(ConsoleLocale ui)
    {
        var s = Snapshot();
        string service = s.Paused ? ui.Format(UiText.AgentPaused, s.Pid) :
            !s.CliEnabled && !s.McpEnabled ? ui.Format(UiText.AgentStopped, s.Pid) :
            s.CliEnabled && s.McpEnabled ? ui.Format(UiText.AgentRunningBoth, s.Pid) :
            s.CliEnabled ? ui.Format(UiText.AgentRunningCli, s.Pid) : ui.Format(UiText.AgentRunningMcp, s.Pid);
        string http = s.HttpEnabled ? ui.Format(UiText.AgentHttpApplied, s.HttpUrl ?? s.HttpPort.ToString(CultureInfo.InvariantCulture)) : ui[UiText.AgentHttpOff];
        return string.Create(CultureInfo.InvariantCulture, $"{service}; HTTP: {http}; CLI: {ui.State(s.CliEnabled)}; MCP: {ui.State(s.McpEnabled)}; {ui.Select("Read-only", "只读")}: {ui.State(s.ReadOnly)}");
    }
    private static int ParsePort(string value, ConsoleLocale ui) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) && port is 0 or >= 1024 and <= 65535
        ? port : throw new FormatException(ui[UiText.AgentPortError]);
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
    private Func<VariableInspector?> inspector = static () => null;
    private SnapshotCommands? snapshots;
    private DebugCommandQueue? console;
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
    internal void AttachSession(Func<VariableInspector?> variables, SnapshotCommands? snapshots, DebugCommandQueue console)
    { inspector = variables; this.snapshots = snapshots; this.console = console; }
    internal void ResetSession()
    {
        static void Cancel(Pending item) => item.Reply.TrySetResult(Failure(item.Request, "session_changed", "The game session changed."));
        if (activeInput is { } active) Cancel(active.Pending);
        activeInput = null; frame = null; renderer = null; startedAt = 0;
        lock (gate) while (pending.TryDequeue(out var item)) Cancel(item);
    }
    internal ControlVariableRow InspectVariableForTesting(string address) => (inspector() ?? throw new InvalidOperationException("The debug variable session is unavailable.")).ControlGet(address);
    internal void Drain(GameFrame current, PresentationRenderer currentRenderer)
    {
        frame = current; renderer = currentRenderer; startedAt = current.Now;
        try { CompleteInput(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (activeInput is { } active) active.Pending.Reply.TrySetResult(Failure(active.Pending.Request, ErrorCode(e), e.Message));
            activeInput = null;
        }
        for (int i = 0; i < 32; i++)
        {
            Pending? item; lock (gate) { if (!pending.TryDequeue(out item)) break; }
            if (item.Reply.Task.IsCompleted) continue;
            try
            {
                if (readOnly() && item.Request.Method is "click" or "drag" or "key" or "move" or "text" or "advance")
                { item.Reply.TrySetResult(Failure(item.Request, "read_only", "The Player is in read-only mode.")); continue; }
                if (vmPaused() && item.Request.Method is "click" or "drag" or "key" or "move" or "text" or "advance")
                { item.Reply.TrySetResult(Failure(item.Request, "paused", "The VM is paused by the Agent.")); continue; }
                if (IsCrossFrameInput(item.Request)) { BeginInput(item); break; }
                if (item.Request.Method == "wait")
                {
                    int timeout = item.Request.Params.TryGetProperty("timeoutMs", out var timeoutValue) && timeoutValue.TryGetInt32(out int timeoutMs) ? timeoutMs : 10000;
                    int durationMs = 0; bool hasMs = item.Request.Params.TryGetProperty("ms", out var durationValue) && durationValue.TryGetInt32(out durationMs);
                    bool hasPredicate = item.Request.Params.EnumerateObject().Any(property => property.Name is "text" or "target" or "menu" or "page" or "waitingForInput" or "idle" or "flipDone");
                    bool hasCondition = hasMs || hasPredicate;
                    bool elapsed = hasMs && Environment.TickCount64 - item.EnqueuedTick >= Math.Max(0, durationMs);
                    if (!hasCondition || hasMs && elapsed && (!hasPredicate || WaitCondition(item.Request)) || !hasMs && hasPredicate && WaitCondition(item.Request)) item.Reply.TrySetResult(Ok(item.Request, Status()));
                    else if (Environment.TickCount64 - item.EnqueuedTick >= Math.Max(0, timeout)) item.Reply.TrySetResult(Ok(item.Request, Status(timedOut: true)));
                    else { lock (gate) pending.Enqueue(item); break; }
                    continue;
                }
                if (item.Request.Method is "snapshot_restore" or "snapshots_restore" && !Paused && !readOnly() && snapshots is not null && console is not null)
                {
                    // Drain runs inside BeginFrame/EndFrame. Only the next presented boundary can replace its renderer.
                    var id = RequiredStringParameter(item.Request, "id");
                    _ = RestoreAtBoundary(item, console.Submit("snapshot restore " + CompletionWord.Quote(id, true)));
                    break;
                }
                item.Reply.TrySetResult(Handle(item.Request));
            }
            catch (Exception e) when (e is not OutOfMemoryException) { item.Reply.TrySetResult(Failure(item.Request, ErrorCode(e), e.Message)); }
        }
    }

    private static async Task RestoreAtBoundary(Pending item, Task<DebugReply> work)
    {
        try
        {
            var reply = await work.ConfigureAwait(false);
            item.Reply.TrySetResult(Ok(item.Request, new JsonObject { ["success"] = reply.Success, ["message"] = reply.Text }));
        }
        catch (Exception e) { item.Reply.TrySetResult(Failure(item.Request, "failed", e.Message)); }
    }

    private static string ErrorCode(Exception error) => error.Message.StartsWith("Target not found:", StringComparison.OrdinalIgnoreCase)
        ? "not_found" : error is JsonException or FormatException or ArgumentException or OverflowException ? "invalid_params" : "failed";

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
        if (Paused && method is not ("ping" or "status" or "scene" or "vars_find" or "vars_get" or "vars_locks" or "logs" or "history" or "slots" or "snapshot_list" or "snapshots_list" or "screenshot" or "resume" or "step"))
            return Failure(request, "paused", "The VM is paused by the Agent.");
        if (readOnly() && method is "click" or "move" or "drag" or "key" or "text" or "advance" or "pause" or "resume" or "step" or "var_set" or "var_lock" or "var_unlock" or "cmd" or "snapshot_restore" or "snapshot_save" or "snapshot_delete" or "snapshots_restore" or "snapshots_save" or "snapshots_delete")
            return Failure(request, "read_only", "The Player is in read-only mode.");
        return method switch
        {
            "ping" => Ok(request, new JsonObject { ["ok"] = true }), "status" => Ok(request, Status()), "scene" => Ok(request, Scene()),
            "vars_find" => Ok(request, Variables(request, find: true)), "vars_get" => Ok(request, VariableGet(request)), "vars_locks" => Ok(request, Locks()),
            "logs" => Ok(request, Logs(request)), "history" => Ok(request, History()),
            "slots" => Ok(request, Slots(request)), "snapshot_list" or "snapshots_list" => Ok(request, Snapshots("list", request)),
            "snapshot_save" or "snapshot_restore" or "snapshot_delete" or "snapshots_save" or "snapshots_restore" or "snapshots_delete" =>
                Ok(request, Snapshots(method.StartsWith("snapshots_", StringComparison.Ordinal) ? method[10..] : method[9..], request)),
            "screenshot" => Ok(request, Screenshot(request)), "click" or "move" or "drag" or "key" or "text" or "advance" => Input(request),
            "wait" => Ok(request, Status()), "step" => Step(request), "var_set" => VariableSet(request), "var_lock" => VariableLock(request),
            "var_unlock" => VariableUnlock(request), "cmd" => Command(request),
            "quit" => Quit(request), _ => Failure(request, "method_not_found", "Unknown control method: " + method)
        };
    }

    private bool IsCrossFrameInput(ControlIpcRequest request) => request.Method is "click" or "key" or "drag";
    private void BeginInput(Pending item)
    {
        if (frame is null) { item.Reply.TrySetResult(Failure(item.Request, "failed", "Player is still starting.")); return; }
        frame.Presenter.Build(updateHits: true); Vector2 start = Point(item.Request); Vector2 end = DragEnd(item.Request, start);
        bool right = item.Request.Params.TryGetProperty("button", out var button) && button.GetString()?.Equals("right", StringComparison.OrdinalIgnoreCase) == true;
        int[] keys = item.Request.Method == "key" ? ParseKeys(item.Request) : [];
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
        ["name"] = control.Name,
        ["phase"] = control.Phase,
        ["inputAvailable"] = control.InputAvailable,
        ["activeIndex"] = control.ActiveIndex,
        ["source"] = control.Source,
        ["items"] = new JsonArray(control.Items.Select(item => (JsonNode?)new JsonObject
        {
            ["name"] = item.Name,
            ["enabled"] = item.Enabled,
            ["visible"] = item.Visible,
            ["selected"] = item.Selected,
            ["active"] = item.Active,
            ["settled"] = item.Settled,
            ["leaving"] = item.Leaving,
            ["source"] = item.Source,
            ["animationSource"] = item.AnimationSource,
            ["animationFrame"] = item.AnimationFrame,
            ["normalSource"] = item.NormalSource,
            ["disabledSource"] = item.DisabledSource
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
    private JsonObject Variables(ControlIpcRequest request, bool find)
    {
        var view = inspector() ?? throw new InvalidOperationException("The debug variable session is unavailable.");
        string category = StringParameter(request, "category") ?? StringParameter(request, "scope") ?? "all";
        string type = StringParameter(request, "type") ?? "all";
        string match = StringParameter(request, "match") ?? "name";
        ValidateChoice("category", category, ["all", "global", "status", "persistent", "local", "auto", "system", "frame", "table", "locked", "recent"]);
        ValidateChoice("type", type, ["all", "integer", "int", "float", "boolean", "bool", "string", "str", "array", "table"]);
        ValidateChoice("match", match, ["name", "value", "both"]);
        int offset = IntParameter(request, "offset", 0), limit = IntParameter(request, "limit", 80);
        if (offset < 0) throw new FormatException("Offset must be nonnegative.");
        if (limit is < 1 or > 500) throw new FormatException("Limit must be between 1 and 500.");
        string search = StringParameter(request, "search") ?? "";
        string? parent = StringParameter(request, "parent");
        var page = view.ControlFind(new(search, category, type, match, parent, offset, limit));
        var counts = new JsonObject();
        foreach (var pair in page.Counts) counts[pair.Key] = pair.Value;
        return new JsonObject
        {
            ["total"] = page.Total, ["offset"] = page.Offset, ["limit"] = page.Limit, ["hasMore"] = page.HasMore, ["limited"] = page.Limited,
            ["counts"] = counts,
            ["rows"] = new JsonArray(page.Rows.Select(ToNode).ToArray())
        };
    }

    private JsonObject VariableGet(ControlIpcRequest request)
    {
        string address = RequiredStringParameter(request, "address");
        int offset = IntParameter(request, "offset", 0), limit = IntParameter(request, "limit", 80);
        if (offset < 0) throw new FormatException("Offset must be nonnegative.");
        if (limit is < 1 or > 500) throw new FormatException("Limit must be between 1 and 500.");
        string search = StringParameter(request, "search") ?? "";
        var view = inspector() ?? throw new InvalidOperationException("The debug variable session is unavailable.");
        ControlVariableRow row = view.ControlGet(address);
        var result = ToNode(row);
        if (row.Expandable)
        {
            var page = view.ControlFind(new(Search: search, Parent: address, Offset: offset, Limit: limit));
            result["total"] = page.Total; result["offset"] = page.Offset; result["limit"] = page.Limit; result["hasMore"] = page.HasMore; result["limited"] = page.Limited;
            result["rows"] = new JsonArray(page.Rows.Select(ToNode).ToArray());
        }
        return result;
    }
    private ControlIpcResponse VariableSet(ControlIpcRequest request)
    {
        string address = RequiredStringParameter(request, "address");
        if (!request.Params.TryGetProperty("value", out JsonElement valueNode) || valueNode.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            throw new FormatException("Missing required parameter 'value'.");
        string value = ScalarText(valueNode);
        string result = (inspector() ?? throw new InvalidOperationException("The debug variable session is unavailable.")).Set(address, value);
        return Ok(request, new JsonObject { ["address"] = address, ["value"] = value, ["result"] = result });
    }
    private ControlIpcResponse VariableLock(ControlIpcRequest request)
    {
        string address = RequiredStringParameter(request, "address");
        string? value = request.Params.TryGetProperty("value", out var node) && node.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined ? ScalarText(node) : null;
        var view = inspector() ?? throw new InvalidOperationException("The debug variable session is unavailable.");
        string result = view.Lock(address, value); ControlVariableRow locked = view.ControlGet(address);
        return Ok(request, new JsonObject { ["address"] = locked.Address, ["locked"] = true, ["value"] = locked.LockValue ?? locked.Value, ["result"] = result });
    }
    private ControlIpcResponse VariableUnlock(ControlIpcRequest request)
    {
        string address = RequiredStringParameter(request, "address");
        string result = (inspector() ?? throw new InvalidOperationException("The debug variable session is unavailable.")).Unlock(address);
        return Ok(request, new JsonObject { ["address"] = address, ["unlocked"] = true, ["result"] = result });
    }
    private JsonObject Locks() => new()
    {
        ["locks"] = new JsonArray((inspector() ?? throw new InvalidOperationException("The debug variable session is unavailable.")).ControlLocks().Select(lockInfo => (JsonNode?)new JsonObject
        {
            ["address"] = lockInfo.Address, ["category"] = lockInfo.Category, ["persistent"] = lockInfo.Persistent, ["context"] = lockInfo.Context,
            ["type"] = lockInfo.Type, ["value"] = lockInfo.Value, ["missing"] = lockInfo.Missing, ["blocked"] = lockInfo.Blocked
        }).ToArray())
    };
    private static JsonObject ToNode(ControlVariableRow row) => new()
    {
        ["address"] = row.Address, ["category"] = row.Category, ["persistent"] = row.Persistent, ["context"] = row.Context,
        ["type"] = row.Type, ["value"] = row.Value, ["writable"] = row.Writable, ["expandable"] = row.Expandable, ["locked"] = row.Locked,
        ["lockValue"] = row.LockValue, ["translatedName"] = row.TranslatedName, ["field"] = row.Field
    };
    private static string? StringParameter(ControlIpcRequest request, string name) =>
        request.Params.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static string RequiredStringParameter(ControlIpcRequest request, string name)
    {
        string? value = StringParameter(request, name);
        return string.IsNullOrWhiteSpace(value) ? throw new FormatException($"Missing required parameter '{name}'.") : value;
    }
    private static string ScalarText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number when value.TryGetInt64(out long integer) => integer.ToString(CultureInfo.InvariantCulture),
        JsonValueKind.Number when value.TryGetDouble(out double number) && double.IsFinite(number) => number.ToString("R", CultureInfo.InvariantCulture),
        JsonValueKind.True => "true", JsonValueKind.False => "false",
        _ => throw new FormatException("value must be a JSON string, number, or boolean.")
    };
    private static int IntParameter(ControlIpcRequest request, string name, int fallback) =>
        !request.Params.TryGetProperty(name, out var value) ? fallback : value.TryGetInt32(out int result) ? result : throw new FormatException($"{name} must be an integer.");
    private static void ValidateChoice(string name, string value, IReadOnlyList<string> choices)
    {
        if (!choices.Contains(value, StringComparer.OrdinalIgnoreCase)) throw new FormatException($"Invalid {name} '{value}'. Expected one of: {string.Join(", ", choices)}.");
    }
    private JsonObject Logs(ControlIpcRequest request)
    {
        LogLevel? level = request.Params.TryGetProperty("level", out var levelNode) && Enum.TryParse<LogLevel>(levelNode.GetString(), true, out var parsedLevel) ? parsedLevel : null;
        LogSource? source = request.Params.TryGetProperty("source", out var sourceNode) && Enum.TryParse<LogSource>(sourceNode.GetString(), true, out var parsedSource) ? parsedSource : null;
        int limit = request.Params.TryGetProperty("limit", out var limitNode) && limitNode.TryGetInt32(out int requested) ? requested : 100;
        return new JsonObject
        {
            ["entries"] = new JsonArray(log.Recent(limit, level, source).Select(line => (JsonNode?)new JsonObject
            {
                ["sequence"] = line.Sequence,
                ["time"] = line.Time,
                ["level"] = line.Level.ToString(),
                ["source"] = line.Source.ToString(),
                ["message"] = line.Message
            }).ToArray())
        };
    }
    private JsonObject History() => new()
    {
        ["entries"] = new JsonArray((frame?.Vm.History ?? []).Select(entry => (JsonNode?)new JsonObject
        {
            ["group"] = entry.Group,
            ["text"] = entry.Text,
            ["script"] = entry.Script,
            ["command"] = entry.Command,
            ["page"] = entry.Page,
            ["timestamp"] = entry.Timestamp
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
                ["id"] = row.Id,
                ["saved"] = row.Saved,
                ["text"] = row.Text,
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
        string? savedPath = null;
        if (request.Params.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String && path.GetString() is { Length: > 0 } file)
        { File.WriteAllBytes(file, stream.ToArray()); savedPath = Path.GetFullPath(file); }
        return new JsonObject { ["mimeType"] = "image/png", ["base64"] = base64, ["width"] = image.Width, ["height"] = image.Height, ["path"] = savedPath };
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
            int[] keys = ParseKeys(request);
            frame.Input.Apply(Mouse(point) with { PressedKeys = keys, DownKeys = keys }, frame.Now); frame.Input.Apply(Mouse(point) with { ReleasedKeys = keys }, frame.Now);
        }
        else if (action == "drag") { frame.Input.Apply(Mouse(point, down: true), frame.Now); frame.Input.Apply(Mouse(point) with { LeftReleased = true }, frame.Now); }
        return Ok(request, new JsonObject { ["ok"] = true, ["scene"] = Scene() });
    }
    private ControlIpcResponse Step(ControlIpcRequest request)
    {
        int frames = request.Params.TryGetProperty("frames", out var frameNode) && frameNode.TryGetInt32(out int parsed) ? parsed : 1;
        if (frames < 1) throw new FormatException("frames must be a positive integer.");
        stepVm(frames);
        return Ok(request, new JsonObject { ["paused"] = false, ["stepped"] = frames });
    }
    private ControlIpcResponse Command(ControlIpcRequest request)
    {
        string commandText = RequiredStringParameter(request, "command");
        if (command?.Invoke(commandText) is not { } reply) return Failure(request, "unavailable", "The console command port is unavailable.");
        return reply.Success ? Ok(request, new JsonObject { ["reply"] = reply.Text }) : Failure(request, "failed", reply.Text);
    }
    private ControlIpcResponse Quit(ControlIpcRequest request) { if (frame is not null) frame.Stop = true; return Ok(request, new JsonObject { ["quitting"] = true }); }
    private Vector2 Point(ControlIpcRequest request)
    {
        bool hasX = request.Params.TryGetProperty("x", out var x), hasY = request.Params.TryGetProperty("y", out var y);
        if (hasX != hasY) throw new FormatException("x and y must be supplied together.");
        if (hasX && x.TryGetSingle(out float px) && y.TryGetSingle(out float py) && float.IsFinite(px) && float.IsFinite(py)) return new(px, py);
        if (hasX) throw new FormatException("x and y must be finite numbers.");
        if (request.Params.TryGetProperty("target", out var target))
        {
            if (target.ValueKind != JsonValueKind.String) throw new FormatException("target must be a string.");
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
        bool hasToX = request.Params.TryGetProperty("toX", out var toX), hasToY = request.Params.TryGetProperty("toY", out var toY);
        if (hasToX != hasToY) throw new FormatException("toX and toY must be supplied together.");
        if (hasToX && toX.TryGetSingle(out float px) && toY.TryGetSingle(out float py) && float.IsFinite(px) && float.IsFinite(py)) return new(px, py);
        if (hasToX) throw new FormatException("toX and toY must be finite numbers.");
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
    private static int[] ParseKeys(ControlIpcRequest request)
    {
        if (!request.Params.TryGetProperty("key", out var node) || node.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            throw new FormatException("Missing required parameter 'key'. Examples: ENTER, SPACE, ESC, TAB, UP, CTRL+S, A, or a numeric key code.");
        if (node.TryGetInt32(out int number) && number >= 0) return [number];
        if (node.ValueKind == JsonValueKind.String)
        {
            string text = node.GetString() ?? "";
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number >= 0) return [number];
            if (ScenarioKeys.TryGet(text, out int[] named)) return named;
        }
        throw new FormatException("Unknown key. Examples: ENTER, SPACE, ESC, TAB, UP, CTRL+S, A, or a numeric key code.");
    }
    private static ControlIpcResponse Ok(ControlIpcRequest request, JsonObject result) => new(request.Jsonrpc, request.Id, ControlJson.ToElement(result));
    private static ControlIpcResponse Failure(ControlIpcRequest request, string code, string message) => new(request.Jsonrpc, request.Id, Error: new(code, message));
}
