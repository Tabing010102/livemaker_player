using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LiveMaker.Core.Host;

namespace LiveMaker.Core.Control;

/// <summary>Metadata advertised by a running Player control endpoint.</summary>
public sealed record ControlInstance(
    int Pid,
    string Endpoint,
    string Token,
    string GamePath,
    string GameDirectory,
    string Title,
    DateTimeOffset StartedUtc,
    bool CliEnabled,
    bool McpEnabled,
    bool HttpEnabled,
    string? HttpUrl,
    bool ReadOnly);

/// <summary>One authenticated request transported over the local NDJSON control channel.</summary>
public sealed record ControlIpcRequest(
    string Jsonrpc,
    long Id,
    string Token,
    string Client,
    string Method,
    JsonElement Params);

public sealed record ControlIpcResponse(
    string Jsonrpc,
    long Id,
    JsonElement? Result = null,
    ControlError? Error = null);

public sealed record ControlError(string Code, string Message, JsonElement? Data = null);

public sealed class ControlProtocolException(string message) : IOException(message);

/// <summary>Shared source-generated JSON contracts used by Player and the CLI.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(ControlInstance))]
[JsonSerializable(typeof(ControlInstance[]))]
[JsonSerializable(typeof(ControlIpcRequest))]
[JsonSerializable(typeof(ControlIpcResponse))]
[JsonSerializable(typeof(ControlError))]
[JsonSerializable(typeof(McpJsonRpcRequest))]
[JsonSerializable(typeof(McpJsonRpcResponse))]
[JsonSerializable(typeof(McpError))]
[JsonSerializable(typeof(McpTool))]
[JsonSerializable(typeof(McpTool[]))]
[JsonSerializable(typeof(McpContentBlock))]
[JsonSerializable(typeof(McpContentBlock[]))]
[JsonSerializable(typeof(JsonObject))]
public sealed partial class ControlJsonContext : JsonSerializerContext;

/// <summary>Trim-safe JSON helpers for the shared control and MCP payloads.</summary>
public static class ControlJson
{
    public static JsonElement ToElement(JsonObject value) =>
        JsonSerializer.SerializeToElement(value, ControlJsonContext.Default.JsonObject);

    public static string Serialize(JsonObject value) =>
        JsonSerializer.Serialize(value, ControlJsonContext.Default.JsonObject);

    public static JsonObject Empty() => new();

    public static JsonObject McpInitialize() => new()
    {
        ["protocolVersion"] = "2025-03-26",
        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
        ["serverInfo"] = new JsonObject { ["name"] = "lmplayer", ["version"] = "0.1.3-dev" }
    };

    public static JsonObject McpTools(IReadOnlyList<McpTool> tools) => new()
    {
        ["tools"] = JsonSerializer.SerializeToNode(tools.ToArray(), ControlJsonContext.Default.McpToolArray)
    };

    public static JsonObject McpContent(params McpContentBlock[] blocks) => new()
    {
        ["content"] = JsonSerializer.SerializeToNode(blocks, ControlJsonContext.Default.McpContentBlockArray)
    };
}

/// <summary>Reads and writes per-process registration files under the Player data root.</summary>
public static class ControlInstanceRegistry
{
    private static readonly Lock Gate = new();

    public static string DirectoryPath => Path.Combine(PlayerDataPaths.Root, "run");

    public static string PathFor(int pid) => Path.Combine(DirectoryPath, "instance-" + pid.ToString(CultureInfo.InvariantCulture) + ".json");

    public static ControlInstance Create(string gamePath, string? title, bool cliEnabled, bool mcpEnabled, bool httpEnabled, string? httpUrl,
        bool readOnly, int? pid = null, string? endpoint = null, string? token = null, DateTimeOffset? startedUtc = null)
    {
        int actualPid = pid ?? Environment.ProcessId;
        string actualEndpoint = endpoint ?? EndpointFor(actualPid);
        string actualToken = token ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        string fullGamePath = System.IO.Path.GetFullPath(gamePath);
        return new(actualPid, actualEndpoint, actualToken, fullGamePath, System.IO.Path.GetDirectoryName(fullGamePath) ?? fullGamePath,
            title ?? System.IO.Path.GetFileNameWithoutExtension(fullGamePath), startedUtc ?? DateTimeOffset.UtcNow,
            cliEnabled, mcpEnabled, httpEnabled, httpUrl, readOnly);
    }

    public static string EndpointFor(int pid)
    {
        string suffix = RandomNumberGenerator.GetHexString(8).ToLowerInvariant();
        return OperatingSystem.IsWindows()
            ? "lmplayer-ctl-" + pid.ToString(CultureInfo.InvariantCulture) + "-" + suffix
            : Path.Combine(DirectoryPath, "lmplayer-ctl-" + pid.ToString(CultureInfo.InvariantCulture) + "-" + suffix + ".sock");
    }

    public static void Publish(ControlInstance instance)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(DirectoryPath);
            string path = PathFor(instance.Pid);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(instance, ControlJsonContext.Default.ControlInstance), new UTF8Encoding(false));
            File.Move(temporary, path, true);
        }
    }

    public static void Remove(int? pid = null)
    {
        try { File.Delete(PathFor(pid ?? Environment.ProcessId)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static ControlInstance? Read(int pid)
    {
        try
        {
            string path = PathFor(pid);
            if (!File.Exists(path)) return null;
            var value = JsonSerializer.Deserialize(File.ReadAllBytes(path), ControlJsonContext.Default.ControlInstance);
            return value;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static ControlInstance[] List()
    {
        if (!Directory.Exists(DirectoryPath)) return [];
        var results = new List<ControlInstance>();
        foreach (string path in Directory.EnumerateFiles(DirectoryPath, "instance-*.json"))
        {
            ControlInstance? instance = null;
            try { instance = JsonSerializer.Deserialize(File.ReadAllBytes(path), ControlJsonContext.Default.ControlInstance); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            if (instance is null) continue;
            bool alive;
            try
            {
                using var process = Process.GetProcessById(instance.Pid);
                alive = !process.HasExited;
            }
            catch (ArgumentException) { alive = false; }
            catch (InvalidOperationException) { alive = false; }
            catch (System.ComponentModel.Win32Exception) { alive = false; }
            if (!alive)
            {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                continue;
            }
            results.Add(instance);
        }
        return results.OrderBy(i => i.Pid).ToArray();
    }
}

/// <summary>Authenticated local transport. Each request and response occupies one UTF-8 JSON line.</summary>
public sealed class ControlIpcServer : IAsyncDisposable
{
    private readonly string endpoint;
    private readonly string token;
    private readonly Func<ControlIpcRequest, CancellationToken, Task<ControlIpcResponse>> handler;
    private readonly CancellationTokenSource stop = new();
    private Task? acceptLoop;
    private Socket? unixListener;

    public ControlIpcServer(string endpoint, string token, Func<ControlIpcRequest, CancellationToken, Task<ControlIpcResponse>> handler)
    {
        this.endpoint = endpoint; this.token = token; this.handler = handler;
    }

    public void Start()
    {
        if (acceptLoop is not null) throw new InvalidOperationException("The control server is already running.");
        acceptLoop = OperatingSystem.IsWindows() ? AcceptPipesAsync(stop.Token) : AcceptUnixAsync(stop.Token);
    }

    private async Task AcceptPipesAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(endpoint, PipeDirection.InOut, 64, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 8192, 8192);
            try
            {
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                _ = HandleAsync(pipe, cancellationToken);
            }
            catch (OperationCanceledException) { pipe.Dispose(); break; }
            catch (IOException) { pipe.Dispose(); if (!cancellationToken.IsCancellationRequested) await Task.Yield(); }
        }
    }

    private async Task AcceptUnixAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(endpoint)!);
        try { File.Delete(endpoint); } catch (IOException) { }
        unixListener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        unixListener.Bind(new UnixDomainSocketEndPoint(endpoint));
        try
        {
#pragma warning disable CA1416
            File.SetUnixFileMode(endpoint, UnixFileMode.UserRead | UnixFileMode.UserWrite);
#pragma warning restore CA1416
        }
        catch (PlatformNotSupportedException) { }
        unixListener.Listen(64);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                Socket socket = await unixListener.AcceptAsync(cancellationToken).ConfigureAwait(false);
                _ = HandleAsync(new NetworkStream(socket, ownsSocket: true), cancellationToken);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task HandleAsync(Stream stream, CancellationToken cancellationToken)
    {
        await using var ownedStream = stream;
        using var reader = new StreamReader(ownedStream, new UTF8Encoding(false), false, 8192, leaveOpen: true);
        using var writer = new StreamWriter(ownedStream, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        try
        {
            string? line;
            while (!cancellationToken.IsCancellationRequested && (line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) is not null)
            {
                ControlIpcResponse response;
                try
                {
                    var request = JsonSerializer.Deserialize(line, ControlJsonContext.Default.ControlIpcRequest)
                        ?? throw new JsonException("Empty control request.");
                    if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(request.Token)))
                        response = new(request.Jsonrpc, request.Id, Error: new("unauthorized", "The control token is invalid."));
                    else response = await handler(request, cancellationToken).ConfigureAwait(false);
                }
                catch (JsonException e) { response = new("2.0", 0, Error: new("invalid_request", e.Message)); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException)
                { response = new("2.0", 0, Error: new("invalid_request", e.Message)); }
                await writer.WriteLineAsync(JsonSerializer.Serialize(response, ControlJsonContext.Default.ControlIpcResponse)).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try { unixListener?.Dispose(); } catch (ObjectDisposedException) { }
        if (acceptLoop is not null)
        {
            try { await acceptLoop.ConfigureAwait(false); } catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
        }
        if (!OperatingSystem.IsWindows()) try { File.Delete(endpoint); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        stop.Dispose();
    }
}

/// <summary>Client used by both the control CLI and the stdio MCP bridge.</summary>
public sealed class ControlIpcClient : IAsyncDisposable, IDisposable
{
    private readonly ControlInstance instance;
    private readonly string client;
    private long nextId;

    public ControlIpcClient(ControlInstance instance, string client = "cli") => (this.instance, this.client) = (instance, client);

    public async Task<ControlIpcResponse> RequestAsync(string method, JsonElement parameters = default, CancellationToken cancellationToken = default)
    {
        if (!instance.CliEnabled && client == "cli") throw new ControlProtocolException("CLI control is disabled for this Player instance.");
        if (client.StartsWith("mcp", StringComparison.Ordinal) && !instance.McpEnabled)
            throw new ControlProtocolException("MCP is disabled. Enable it in F3 → Tools → Agent control, or launch with --mcp.");
        Stream stream;
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", instance.Endpoint, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(cancellationToken).ConfigureAwait(false); stream = pipe;
        }
        else
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(instance.Endpoint), cancellationToken).ConfigureAwait(false);
            stream = new NetworkStream(socket, ownsSocket: true);
        }
        await using var ownedStream = stream;
        using var reader = new StreamReader(ownedStream, new UTF8Encoding(false), false, 8192, leaveOpen: true);
        using var writer = new StreamWriter(ownedStream, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        long id = Interlocked.Increment(ref nextId);
        var request = new ControlIpcRequest("2.0", id, instance.Token, client, method, parameters.ValueKind == JsonValueKind.Undefined ? EmptyObject() : parameters);
        await writer.WriteLineAsync(JsonSerializer.Serialize(request, ControlJsonContext.Default.ControlIpcRequest)).ConfigureAwait(false);
        string line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) ?? throw new ControlProtocolException("The Player closed the control connection.");
        return JsonSerializer.Deserialize(line, ControlJsonContext.Default.ControlIpcResponse)
            ?? throw new ControlProtocolException("The Player returned an empty control response.");
    }

    public ControlIpcResponse Request(string method, JsonElement parameters = default, CancellationToken cancellationToken = default) =>
        RequestAsync(method, parameters, cancellationToken).GetAwaiter().GetResult();

    public ControlIpcResponse Request(string method, JsonObject parameters, CancellationToken cancellationToken = default) =>
        RequestAsync(method, ControlJson.ToElement(parameters), cancellationToken).GetAwaiter().GetResult();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public void Dispose() => DisposeAsync().GetAwaiter().GetResult();

    private static JsonElement EmptyObject() => JsonDocument.Parse("{}").RootElement.Clone();
}
