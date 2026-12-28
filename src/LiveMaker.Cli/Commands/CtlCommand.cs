using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Control;

namespace LiveMaker.Cli.Commands;

public sealed class CtlCommand : ICliCommand
{
    public string Name => "ctl";
    public string Description => "Control a running LiveMaker Player over its local authenticated IPC endpoint.";
    public string Usage => "ctl list [--json] | ctl launch GAME [options] | ctl COMMAND [--pid PID] [--json]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            if (arguments.Length == 0) return UsageError(context, "ctl requires a subcommand.");
            string command = arguments[0];
            var args = arguments[1..];
            if (command.Equals("list", StringComparison.OrdinalIgnoreCase)) return List(context, args);
            if (command.Equals("launch", StringComparison.OrdinalIgnoreCase)) return Launch(context, args);
            var options = ParseOptions(args);
            using var client = new SyncClient(Select(options.Pid), "cli");
            string method = command switch
            {
                "var-get" => "vars_get", "var-set" => "var_set", "var-lock" => "var_lock", "var-unlock" => "var_unlock",
                "text-input" => "text", "quit" => "cmd", "snapshot" => "snapshots_" + (options.Rest.FirstOrDefault() ?? "list"),
                "targets" => "scene", "text" => "scene", "vars" => "vars_find", "locks" => "vars_locks",
                _ => command
            };
            JsonElement parameters = Parameters(command, options);
            if (command == "quit") parameters = ControlJson.ToElement(new JsonObject { ["command"] = "quit" });
            ControlIpcResponse response = client.Request(method, parameters, options.TimeoutMs);
            if (response.Error is { } error)
            {
                context.Error.WriteLine(error.Message);
                return error.Code.Equals("timeout", StringComparison.OrdinalIgnoreCase) ? 3 : 1;
            }
            Write(context.Output, response.Result, options.Json);
            return 0;
        }
        catch (CtlUsageException e) { return UsageError(context, e.Message); }
        catch (Exception e) { context.Error.WriteLine(e.Message); return 1; }
    }

    private static int List(CommandContext context, string[] arguments)
    {
        bool json = arguments.Contains("--json", StringComparer.Ordinal);
        if (arguments.Any(a => a is not "--json")) return UsageError(context, "Usage: lmplayer ctl list [--json]");
        var instances = ControlInstanceRegistry.List();
        if (json) context.Output.WriteLine(JsonSerializer.Serialize(instances, ControlJsonContext.Default.ControlInstanceArray));
        else foreach (var item in instances) context.Output.WriteLine($"{item.Pid}\t{item.Title}\t{item.Endpoint}\tCLI={(item.CliEnabled ? "on" : "off")} MCP={(item.McpEnabled ? "on" : "off")}");
        return 0;
    }

    private static int Launch(CommandContext context, string[] arguments)
    {
        if (arguments.Length == 0 || arguments[0].StartsWith("-", StringComparison.Ordinal)) return UsageError(context, "Usage: lmplayer ctl launch GAME [--hidden] [--readonly] [--mcp] [--mcp-http] [--mcp-http-port N]");
        string game = arguments[0]; bool hidden = false, readOnly = false, mcp = false, http = false, json = false; int port = 0, timeout = 10000;
        for (int i = 1; i < arguments.Length; i++)
        {
            switch (arguments[i])
            {
                case "--hidden": hidden = true; break;
                case "--readonly": readOnly = true; break;
                case "--mcp": mcp = true; break;
                case "--mcp-http": http = true; break;
                case "--json": json = true; break;
                case "--mcp-http-port": port = Int(arguments, ref i); break;
                case "--timeout-ms": timeout = Int(arguments, ref i); break;
                default: throw new CtlUsageException("Unknown launch option: " + arguments[i]);
            }
        }
        ControlInstance found = LaunchInstance(game, hidden, readOnly, mcp, http, port, timeout);
        if (json) context.Output.WriteLine(JsonSerializer.Serialize(found, ControlJsonContext.Default.ControlInstance));
        else context.Output.WriteLine($"PID {found.Pid}\nEndpoint {found.Endpoint}\nTitle {found.Title}");
        return 0;
    }

    internal static ControlInstance LaunchInstance(string game, bool hidden, bool readOnly, bool mcp, bool http, int port, int timeout)
    {
        string? player = FindPlayer();
        if (player is null) throw new FileNotFoundException("Could not locate LiveMaker.Player.exe beside lmplayer.");
        var psi = new ProcessStartInfo(player) { UseShellExecute = false, CreateNoWindow = hidden };
        psi.ArgumentList.Add(Path.GetFullPath(game)); psi.ArgumentList.Add("--control");
        if (hidden) psi.ArgumentList.Add("--hidden"); if (readOnly) psi.ArgumentList.Add("--control-readonly");
        if (mcp) psi.ArgumentList.Add("--mcp"); if (http) psi.ArgumentList.Add("--mcp-http");
        if (http) { psi.ArgumentList.Add("--mcp-http-port"); psi.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture)); }
        using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start the Player.");
        var wait = Stopwatch.StartNew(); ControlInstance? found;
        do { found = ControlInstanceRegistry.List().FirstOrDefault(i => i.Pid == process.Id); if (found is null) Thread.Sleep(50); } while (found is null && wait.ElapsedMilliseconds < timeout);
        return found ?? throw new TimeoutException("Timed out waiting for the Player to publish its control endpoint.");
    }

    private static JsonElement Parameters(string command, ParsedOptions options)
    {
        var rest = options.Rest;
        return command switch
        {
            "click" or "move" or "drag" => ControlJson.ToElement(new JsonObject
            {
                ["target"] = ValueAfter(rest, "--target") ?? rest.FirstOrDefault(v => !v.StartsWith("--", StringComparison.Ordinal)),
                ["x"] = Number(rest, "--x"), ["y"] = Number(rest, "--y"), ["fraction"] = Number(rest, "--fraction"),
                ["button"] = ValueAfter(rest, "--button") ?? "left"
            }),
            "key" => ControlJson.ToElement(new JsonObject { ["key"] = Value(rest, 0, "key") }),
            "text-input" => ControlJson.ToElement(new JsonObject { ["text"] = Value(rest, 0, "text") }),
            "var-get" or "var-set" or "var-lock" or "var-unlock" => ControlJson.ToElement(new JsonObject
            {
                ["address"] = Value(rest, 0, "address"), ["value"] = rest.Length > 1 ? rest[1] : ValueAfter(rest, "--value")
            }),
            "vars" => ControlJson.ToElement(new JsonObject
            {
                ["search"] = rest.FirstOrDefault() ?? "", ["offset"] = NumberAfter(rest, "--offset") ?? 0, ["limit"] = NumberAfter(rest, "--limit") ?? 100
            }),
            "wait" => ControlJson.ToElement(new JsonObject
            {
                ["text"] = ValueAfter(rest, "--text"), ["target"] = ValueAfter(rest, "--target"), ["ms"] = NumberAfter(rest, "--ms"),
                ["timeoutMs"] = NumberAfter(rest, "--timeout-ms") ?? options.TimeoutMs
            }),
            "pause" or "resume" => ControlJson.ToElement(new JsonObject()),
            "step" => ControlJson.ToElement(new JsonObject { ["frames"] = NumberAfter(rest, "--frames") ?? 1, ["frameMs"] = NumberAfter(rest, "--frame-ms") ?? 16 }),
            "cmd" => ControlJson.ToElement(new JsonObject { ["command"] = string.Join(' ', rest) }),
            "snapshot" => ControlJson.ToElement(new JsonObject { ["id"] = rest.ElementAtOrDefault(1) }),
            _ => ControlJson.ToElement(new JsonObject())
        };
    }

    private static ParsedOptions ParseOptions(string[] arguments)
    {
        int? pid = null, timeout = 10000; bool json = false; var rest = new List<string>();
        for (int i = 0; i < arguments.Length; i++)
        {
            switch (arguments[i])
            {
                case "--pid": pid = Int(arguments, ref i); break;
                case "--timeout-ms": timeout = Int(arguments, ref i); break;
                case "--json": json = true; break;
                default: rest.Add(arguments[i]); break;
            }
        }
        return new(pid, timeout.Value, json, rest.ToArray());
    }

    private static ControlInstance Select(int? pid)
    {
        if (pid is int selected) return ControlInstanceRegistry.Read(selected) ?? throw new CtlUsageException($"No running Player instance with PID {selected}.");
        var instances = ControlInstanceRegistry.List();
        return instances.Length switch { 1 => instances[0], 0 => throw new CtlUsageException("No running Player instances."), _ => throw new CtlUsageException("More than one Player is running; use --pid.") };
    }

    private static void Write(TextWriter output, JsonElement? result, bool json)
    {
        if (result is not { } value) { output.WriteLine("null"); return; }
        output.WriteLine(value.GetRawText());
    }

    private static string Value(IReadOnlyList<string> values, int index, string name) => values.Count > index && !values[index].StartsWith("--", StringComparison.Ordinal) ? values[index] : throw new CtlUsageException("Missing " + name + ".");
    private static string? ValueAfter(IReadOnlyList<string> values, string name) { int i = Array.IndexOf(values.ToArray(), name); return i >= 0 && i + 1 < values.Count ? values[i + 1] : null; }
    private static double? Number(IReadOnlyList<string> values, string name) => double.TryParse(ValueAfter(values, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;
    private static int? NumberAfter(IReadOnlyList<string> values, string name) => int.TryParse(ValueAfter(values, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;
    private static int Int(string[] values, ref int index) => ++index < values.Length && int.TryParse(values[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : throw new CtlUsageException("Expected an integer after " + values[index - 1] + ".");
    private static int UsageError(CommandContext context, string message) { context.Error.WriteLine(message); return 2; }
    private static string? FindPlayer()
    {
        foreach (string candidate in new[] { Path.Combine(AppContext.BaseDirectory, "LiveMaker.Player.exe"), Path.Combine(AppContext.BaseDirectory, "..", "LiveMaker.Player", "LiveMaker.Player.exe") })
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        return null;
    }

    private sealed record ParsedOptions(int? Pid, int TimeoutMs, bool Json, string[] Rest);
    private sealed class CtlUsageException(string message) : Exception(message);
    private sealed class SyncClient(ControlInstance instance, string client) : IDisposable
    {
        private readonly ControlIpcClient inner = new(instance, client);
        public ControlIpcResponse Request(string method, JsonElement parameters, int timeoutMs) => inner.Request(method, parameters, new CancellationTokenSource(timeoutMs).Token);
        public void Dispose() { inner.DisposeAsync().GetAwaiter().GetResult(); }
    }
}
