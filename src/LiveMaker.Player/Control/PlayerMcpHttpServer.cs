using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveMaker.Core.Control;

namespace LiveMaker.Player.Control;

/// <summary>Small loopback-only Streamable HTTP MCP listener. It deliberately avoids HttpListener permissions.</summary>
internal sealed class PlayerMcpHttpServer : IDisposable
{
    private readonly string token;
    private readonly Func<McpJsonRpcRequest, Task<McpJsonRpcResponse>> handler;
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop = new();
    private Task? loop;
    internal int Port { get; private set; }
    internal string Url => $"http://127.0.0.1:{Port}/mcp";

    internal PlayerMcpHttpServer(int port, string token, Func<McpJsonRpcRequest, Task<McpJsonRpcResponse>> handler)
    {
        if (port is not 0 and < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(port), "HTTP MCP port must be 0 or 1024–65535.");
        this.token = token; this.handler = handler; listener = new TcpListener(IPAddress.Loopback, port);
    }

    internal void Start()
    {
        listener.Start(); Port = ((IPEndPoint)listener.LocalEndpoint).Port; loop = AcceptAsync(stop.Token);
    }

    private async Task AcceptAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                _ = ProcessAsync(client, cancellationToken);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task ProcessAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using var ownedClient = client;
        await using NetworkStream stream = client.GetStream();
        using var reader = new StreamReader(stream, new UTF8Encoding(false), false, 16 * 1024, leaveOpen: true);
        try
        {
            string? requestLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (requestLine is null) return;
            string[] lineParts = requestLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (lineParts.Length != 3) { await Reply(stream, 400, "Invalid HTTP request.", null, cancellationToken); return; }
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string? header;
            while (!string.IsNullOrEmpty(header = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)))
            {
                int split = header.IndexOf(':'); if (split <= 0) continue;
                headers[header[..split].Trim()] = header[(split + 1)..].Trim();
            }
            if (!IsAuthorized(headers)) { await Reply(stream, 401, "Unauthorized.", null, cancellationToken); return; }
            if (!IsAllowedOrigin(headers)) { await Reply(stream, 403, "Origin is not allowed.", null, cancellationToken); return; }
            if (lineParts[2] != "HTTP/1.1" || lineParts[1] != "/mcp") { await Reply(stream, 404, "Not found.", null, cancellationToken); return; }
            if (lineParts[0].Equals("DELETE", StringComparison.OrdinalIgnoreCase)) { await Reply(stream, 200, "", null, cancellationToken); return; }
            if (!lineParts[0].Equals("POST", StringComparison.OrdinalIgnoreCase)) { await Reply(stream, 405, "Method not allowed.", null, cancellationToken); return; }
            if (!int.TryParse(headers.GetValueOrDefault("Content-Length"), out int length) || length is < 0 or > 2_000_000)
            { await Reply(stream, 400, "Invalid Content-Length.", null, cancellationToken); return; }
            char[] buffer = new char[length]; int offset = 0;
            while (offset < buffer.Length)
            {
                int read = await reader.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
                if (read == 0) break; offset += read;
            }
            var request = JsonSerializer.Deserialize(new string(buffer, 0, offset), ControlJsonContext.Default.McpJsonRpcRequest);
            if (request is null) { await Reply(stream, 400, "Invalid MCP JSON.", null, cancellationToken); return; }
            var response = await handler(request).ConfigureAwait(false);
            await Reply(stream, 200, JsonSerializer.Serialize(response, ControlJsonContext.Default.McpJsonRpcResponse),
                headers.GetValueOrDefault("Mcp-Session-Id") ?? Guid.NewGuid().ToString("N"), cancellationToken);
        }
        catch (OperationCanceledException) { }
        catch (JsonException) { await Reply(stream, 400, "Invalid MCP JSON.", null, cancellationToken); }
        catch (IOException) { }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await Reply(stream, 500, "MCP server error: " + e.Message, null, cancellationToken);
        }
    }

    private bool IsAuthorized(IReadOnlyDictionary<string, string> headers)
    {
        string? value = headers.GetValueOrDefault("Authorization");
        const string prefix = "Bearer ";
        if (value is null || !value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        byte[] actual = Encoding.UTF8.GetBytes(value[prefix.Length..]); byte[] expected = Encoding.UTF8.GetBytes(token);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static bool IsAllowedOrigin(IReadOnlyDictionary<string, string> headers) => !headers.TryGetValue("Origin", out string? origin) ||
        origin.Equals("http://127.0.0.1", StringComparison.OrdinalIgnoreCase) || origin.Equals("http://localhost", StringComparison.OrdinalIgnoreCase) || origin.Equals("http://[::1]", StringComparison.OrdinalIgnoreCase);

    private static async Task Reply(NetworkStream stream, int status, string body, string? session, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        string head = $"HTTP/1.1 {status} {(status == 200 ? "OK" : status == 401 ? "Unauthorized" : status == 403 ? "Forbidden" : "Error")}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" + (session is null ? "" : "Mcp-Session-Id: " + session + "\r\n") +
            "Content-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.UTF8.GetBytes(head), cancellationToken).ConfigureAwait(false);
        if (bytes.Length > 0) await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        stop.Cancel(); listener.Stop();
        try { loop?.GetAwaiter().GetResult(); } catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
        stop.Dispose();
    }
}
