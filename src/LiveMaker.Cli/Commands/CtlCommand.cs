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
    public string Usage => "ctl [--pid PID] [--timeout-ms MS] [--json] COMMAND [options]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            ParsedGlobal global = ParseGlobal(arguments);
            if (global.Help || global.Rest.Length == 0) { PrintHelp(context.Output, global.Rest.FirstOrDefault()); return 0; }
            string command = global.Rest[0].ToLowerInvariant();
            string[] commandArgs = global.Rest[1..];
            if (command is "help" or "--help" or "-h") { PrintHelp(context.Output, commandArgs.FirstOrDefault()); return 0; }
            if (command == "list") return List(context, commandArgs, global.Json);
            if (command == "launch") return Launch(context, commandArgs, global);

            Invocation invocation = BuildInvocation(command, commandArgs, global);
            using var client = new SyncClient(Select(global.Pid), "cli");
            ControlIpcResponse response = client.Request(invocation.Method, invocation.Parameters, global.TimeoutMs);
            if (response.Error is { } error)
            {
                context.Error.WriteLine(error.Message);
                return error.Code.Equals("timeout", StringComparison.OrdinalIgnoreCase) ? 3 : 1;
            }
            Write(context.Output, command, response.Result, global.Json);
            return 0;
        }
        catch (CtlUsageException e) { context.Error.WriteLine(e.Message); return 2; }
        catch (Exception e) { context.Error.WriteLine(e.Message); return 1; }
    }

    private static ParsedGlobal ParseGlobal(string[] arguments)
    {
        int? pid = null, timeout = 10000; bool json = false, help = false; var rest = new List<string>();
        for (int i = 0; i < arguments.Length; i++)
        {
            switch (arguments[i])
            {
                case "--pid": pid = Int(arguments, ref i, "--pid"); break;
                case "--timeout-ms": timeout = Int(arguments, ref i, "--timeout-ms"); if (timeout < 1) throw new CtlUsageException("--timeout-ms must be positive."); break;
                case "--json": json = true; break;
                case "--help": case "-h": help = true; break;
                default: rest.Add(arguments[i]); break;
            }
        }
        return new(pid, timeout.Value, json, help, rest.ToArray());
    }

    private static int List(CommandContext context, string[] arguments, bool json)
    {
        if (arguments.Length != 0) throw new CtlUsageException("Usage: lmplayer ctl list [--json]");
        var instances = ControlInstanceRegistry.List();
        if (json) context.Output.WriteLine(JsonSerializer.Serialize(instances, ControlJsonContext.Default.ControlInstanceArray));
        else if (instances.Length == 0) context.Output.WriteLine("No running Player instances.");
        else foreach (var item in instances) context.Output.WriteLine($"PID {item.Pid}  {item.Title}  CLI={(item.CliEnabled ? "on" : "off")}  MCP={(item.McpEnabled ? "on" : "off")}  {item.Endpoint}");
        return 0;
    }

    private static int Launch(CommandContext context, string[] arguments, ParsedGlobal global)
    {
        var parsed = ParseSubOptions(arguments, ["hidden", "readonly", "mcp", "mcp-http", "mcp-http-port"]);
        RequirePositionals(parsed, 1, 1, "Usage: lmplayer ctl launch GAME [--hidden] [--readonly] [--mcp] [--mcp-http] [--mcp-http-port N]");
        bool hidden = parsed.Flags.Contains("hidden"), readOnly = parsed.Flags.Contains("readonly"), mcp = parsed.Flags.Contains("mcp"), http = parsed.Flags.Contains("mcp-http");
        int port = parsed.Values.TryGetValue("mcp-http-port", out string? portText) ? ParseInteger(portText!, "--mcp-http-port") : 0;
        ControlInstance found = LaunchInstance(parsed.Positionals[0], hidden, readOnly, mcp, http, port, global.TimeoutMs);
        if (global.Json) context.Output.WriteLine(JsonSerializer.Serialize(found, ControlJsonContext.Default.ControlInstance));
        else context.Output.WriteLine($"PID {found.Pid}\nTitle {found.Title}\nEndpoint {found.Endpoint}");
        return 0;
    }

    internal static ControlInstance LaunchInstance(string game, bool hidden, bool readOnly, bool mcp, bool http, int port, int timeout)
    {
        if (!File.Exists(game) && !Directory.Exists(game)) throw new FileNotFoundException("Game path does not exist.", game);
        if (http && port is not 0 and < 1024 or > 65535) throw new CtlUsageException("MCP HTTP port must be 0 (auto) or 1024–65535.");
        string? player = FindPlayer();
        if (player is null) throw new FileNotFoundException("Could not locate LiveMaker.Player beside lmplayer.");
        var psi = new ProcessStartInfo(player) { UseShellExecute = false, CreateNoWindow = hidden };
        psi.ArgumentList.Add(Path.GetFullPath(game)); psi.ArgumentList.Add("--control");
        if (hidden) psi.ArgumentList.Add("--hidden"); if (readOnly) psi.ArgumentList.Add("--control-readonly");
        if (mcp) psi.ArgumentList.Add("--mcp");
        if (http) { psi.ArgumentList.Add("--mcp-http"); psi.ArgumentList.Add("--mcp-http-port"); psi.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture)); }
        using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start the Player.");
        var wait = Stopwatch.StartNew(); ControlInstance? found;
        do
        {
            if (process.HasExited) throw new InvalidOperationException($"LiveMaker.Player exited before publishing its endpoint (exit code {process.ExitCode}).");
            found = ControlInstanceRegistry.List().FirstOrDefault(i => i.Pid == process.Id); if (found is null) Thread.Sleep(50);
        } while (found is null && wait.ElapsedMilliseconds < timeout);
        return found ?? throw new TimeoutException("Timed out waiting for the Player to publish its control endpoint.");
    }

    private static Invocation BuildInvocation(string command, string[] arguments, ParsedGlobal global)
    {
        if (command is "status" or "scene" or "text" or "targets" or "history" or "pause" or "resume" or "advance" or "quit")
        {
            var parsed = ParseSubOptions(arguments, Array.Empty<string>());
            if (parsed.Positionals.Length != 0) throw new CtlUsageException($"Unknown argument for {command}: {parsed.Positionals[0]}");
            return command switch
            {
                "pause" or "resume" or "advance" => new(command, Empty()),
                "quit" => new("quit", Empty()),
                "text" or "targets" => new("scene", Empty()), _ => new(command, Empty())
            };
        }
        if (command is "vars" or "var-get" or "var-set" or "var-lock" or "var-unlock" or "locks") return Variables(command, arguments);
        if (command is "click" or "move" or "drag") return Pointer(command, arguments);
        if (command == "key") return new("key", Object(("key", RequiredPosition(ParseSubOptions(arguments, Array.Empty<string>()), "KEY"))));
        if (command == "text-input")
        {
            string text = string.Join(' ', arguments);
            if (text.Length == 0) throw new CtlUsageException("Usage: lmplayer ctl text-input TEXT");
            return new("text", Object(("text", text)));
        }
        if (command == "wait") return Wait(arguments, global.TimeoutMs);
        if (command == "screenshot") return Screenshot(arguments);
        if (command == "logs") return Logs(arguments);
        if (command == "slots") return Slots(arguments);
        if (command == "step") return Step(arguments);
        if (command == "snapshot") return Snapshot(arguments);
        if (command == "cmd")
        {
            if (arguments.Length == 0) throw new CtlUsageException("Usage: lmplayer ctl cmd COMMAND...");
            return new("cmd", Object(("command", string.Join(' ', arguments))));
        }
        throw new CtlUsageException($"Unknown ctl command '{command}'. Run 'lmplayer ctl --help'.");
    }

    private static Invocation Variables(string command, string[] arguments)
    {
        string[] allowed = command switch
        {
            "vars" => ["search", "category", "scope", "type", "match", "parent", "offset", "limit"],
            "var-get" => ["search", "offset", "limit"],
            "var-set" => ["value"], "var-lock" => ["value"], "var-unlock" => Array.Empty<string>(), "locks" => Array.Empty<string>(), _ => Array.Empty<string>()
        };
        var parsed = ParseSubOptions(arguments, allowed);
        string? address = command is "var-get" or "var-set" or "var-lock" or "var-unlock" ? RequiredPosition(parsed, "ADDRESS") : null;
        if (command is "var-get" or "var-unlock" && parsed.Positionals.Length != 1) throw new CtlUsageException("Expected exactly ADDRESS.");
        if (command is "var-set" or "var-lock" && (parsed.Positionals.Length < 1 || parsed.Positionals.Length > 2)) throw new CtlUsageException("Expected ADDRESS and optional VALUE.");
        if (command == "locks" && parsed.Positionals.Length != 0) throw new CtlUsageException("locks does not accept positional arguments.");
        if (command == "vars" && parsed.Positionals.Length > 1) throw new CtlUsageException("vars accepts at most one positional SEARCH.");
        var value = new JsonObject();
        if (command == "vars") Put(value, "search", parsed.Values.GetValueOrDefault("search") ?? parsed.Positionals.FirstOrDefault() ?? "");
        if (command == "var-get") Put(value, "address", address); else if (address is not null) Put(value, "address", address);
        if (command == "var-get" && parsed.Values.TryGetValue("search", out string? getSearch)) Put(value, "search", getSearch);
        if (command is "var-set" or "var-lock")
        {
            string? positional = parsed.Positionals.ElementAtOrDefault(1);
            string? option = parsed.Values.GetValueOrDefault("value");
            if (positional is not null && option is not null) throw new CtlUsageException("Provide VALUE either positionally or with --value, not both.");
            if (positional is not null || option is not null) Put(value, "value", positional ?? option);
            else if (command == "var-set") throw new CtlUsageException("Missing VALUE. Use var-set ADDRESS VALUE or --value VALUE.");
        }
        foreach (string name in new[] { "category", "scope", "type", "match", "parent" }) if (parsed.Values.TryGetValue(name, out string? text)) Put(value, name, text);
        foreach (string name in new[] { "offset", "limit" }) if (parsed.Values.TryGetValue(name, out string? text)) Put(value, name, ParseInteger(text!, "--" + name));
        return command switch
        {
            "vars" => new("vars_find", value), "var-get" => new("vars_get", value), "var-set" => new("var_set", value),
            "var-lock" => new("var_lock", value), "var-unlock" => new("var_unlock", value), _ => new("vars_locks", value)
        };
    }

    private static Invocation Pointer(string command, string[] arguments)
    {
        var parsed = ParseSubOptions(arguments, command == "drag" ? ["target", "index", "prefix", "x", "y", "to-x", "to-y", "fraction", "button"] : ["target", "index", "prefix", "x", "y", "button"]);
        string? positional = parsed.Positionals.FirstOrDefault();
        if (parsed.Positionals.Length > 1) throw new CtlUsageException("Too many positional arguments.");
        if (positional is not null && parsed.Values.ContainsKey("target")) throw new CtlUsageException("Provide TARGET either positionally or with --target, not both.");
        var value = new JsonObject();
        if (positional is not null) Put(value, "target", positional);
        foreach ((string option, string json) in new[] { ("target", "target"), ("prefix", "prefix"), ("button", "button") }) if (parsed.Values.TryGetValue(option, out string? text)) Put(value, json, text);
        if (parsed.Values.TryGetValue("index", out string? index)) Put(value, "index", ParseInteger(index!, "--index"));
        foreach ((string option, string json) in new[] { ("x", "x"), ("y", "y"), ("to-x", "toX"), ("to-y", "toY"), ("fraction", "fraction") })
            if (parsed.Values.TryGetValue(option, out string? text)) Put(value, json, ParseDouble(text!, "--" + option));
        if (value["button"]?.GetValue<string>() is { } button && button is not ("left" or "right")) throw new CtlUsageException("--button must be left or right.");
        return new(command, value);
    }

    private static Invocation Wait(string[] arguments, int globalTimeout)
    {
        var parsed = ParseSubOptions(arguments, ["text", "target", "menu", "page", "waiting-for-input", "idle", "flip-done", "ms"]);
        if (parsed.Positionals.Length != 0) throw new CtlUsageException("Usage: lmplayer ctl wait [--text T] [--target NAME] [--menu [NAME]] [--ms N] [--timeout-ms N]");
        var value = new JsonObject();
        foreach ((string option, string json) in new[] { ("text", "text"), ("target", "target") }) if (parsed.Values.TryGetValue(option, out string? text)) Put(value, json, text);
        if (parsed.Values.TryGetValue("menu", out string? menu)) Put(value, "menu", menu is null ? (object)true : menu);
        foreach ((string option, string json) in new[] { ("page", "page"), ("ms", "ms") }) if (parsed.Values.TryGetValue(option, out string? text)) Put(value, json, ParseInteger(text!, "--" + option));
        foreach ((string option, string json) in new[] { ("waiting-for-input", "waitingForInput"), ("idle", "idle"), ("flip-done", "flipDone") }) if (parsed.Values.TryGetValue(option, out string? text)) Put(value, json, ParseBool(text!, "--" + option));
        Put(value, "timeoutMs", globalTimeout);
        return new("wait", value);
    }

    private static Invocation Screenshot(string[] arguments)
    {
        var parsed = ParseSubOptions(arguments, ["path", "max-width"]); var value = new JsonObject();
        if (parsed.Positionals.Length != 0) throw new CtlUsageException("Usage: lmplayer ctl screenshot [--path FILE] [--max-width N]");
        if (parsed.Values.TryGetValue("path", out string? path)) Put(value, "path", path);
        if (parsed.Values.TryGetValue("max-width", out string? width)) Put(value, "maxWidth", ParseInteger(width!, "--max-width"));
        return new("screenshot", value);
    }

    private static Invocation Logs(string[] arguments)
    {
        var parsed = ParseSubOptions(arguments, ["level", "source", "limit"]); var value = new JsonObject();
        if (parsed.Positionals.Length != 0) throw new CtlUsageException("Usage: lmplayer ctl logs [--level L] [--source S] [--limit N]");
        foreach (string name in new[] { "level", "source" }) if (parsed.Values.TryGetValue(name, out string? text)) Put(value, name, text);
        if (parsed.Values.TryGetValue("limit", out string? limit)) Put(value, "limit", ParseInteger(limit!, "--limit"));
        return new("logs", value);
    }

    private static Invocation Slots(string[] arguments)
    {
        var parsed = ParseSubOptions(arguments, ["max-slot"]); if (parsed.Positionals.Length != 0) throw new CtlUsageException("Usage: lmplayer ctl slots [--max-slot N]");
        var value = new JsonObject(); if (parsed.Values.TryGetValue("max-slot", out string? max)) Put(value, "maxSlot", ParseInteger(max!, "--max-slot")); return new("slots", value);
    }

    private static Invocation Step(string[] arguments)
    {
        var parsed = ParseSubOptions(arguments, ["frames"]); if (parsed.Positionals.Length != 0) throw new CtlUsageException("Usage: lmplayer ctl step [--frames N]");
        var value = new JsonObject { ["frames"] = parsed.Values.TryGetValue("frames", out string? frames) ? ParseInteger(frames!, "--frames") : 1 }; return new("step", value);
    }

    private static Invocation Snapshot(string[] arguments)
    {
        var parsed = ParseSubOptions(arguments, Array.Empty<string>()); if (parsed.Positionals.Length is < 0 or > 2) throw new CtlUsageException("Usage: lmplayer ctl snapshot [list|save|restore ID|delete ID]");
        string action = parsed.Positionals.FirstOrDefault() ?? "list"; if (action is not ("list" or "save" or "restore" or "delete")) throw new CtlUsageException("Unknown snapshot action: " + action);
        if (action is "restore" or "delete" && parsed.Positionals.Length != 2) throw new CtlUsageException($"snapshot {action} requires ID.");
        var value = new JsonObject(); if (parsed.Positionals.Length == 2) value["id"] = parsed.Positionals[1]; return new("snapshots_" + action, value);
    }

    private static ParsedSub ParseSubOptions(string[] arguments, IReadOnlyList<string> allowed)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase); var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var positional = new List<string>();
        for (int i = 0; i < arguments.Length; i++)
        {
            string token = arguments[i];
            if (!token.StartsWith("--", StringComparison.Ordinal)) { positional.Add(token); continue; }
            string name = token[2..];
            if (!allowed.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new CtlUsageException("Unknown option: " + token);
            if (name is "hidden" or "readonly" or "mcp" or "mcp-http") { flags.Add(name); continue; }
            if (name == "menu" && (i + 1 >= arguments.Length || arguments[i + 1].StartsWith("--", StringComparison.Ordinal))) { values[name] = null; continue; }
            bool optionalBool = name is "waiting-for-input" or "idle" or "flip-done";
            if (optionalBool && (i + 1 >= arguments.Length || arguments[i + 1].StartsWith("--", StringComparison.Ordinal))) { values[name] = "true"; continue; }
            if (++i >= arguments.Length) throw new CtlUsageException("Missing value after " + token + ".");
            values[name] = arguments[i];
        }
        return new(positional.ToArray(), values, flags);
    }

    private static void RequirePositionals(ParsedSub parsed, int min, int max, string usage)
    { if (parsed.Positionals.Length < min || parsed.Positionals.Length > max) throw new CtlUsageException(usage); }
    private static string RequiredPosition(ParsedSub parsed, string name) => parsed.Positionals.Length == 0 ? throw new CtlUsageException("Missing " + name + ".") : parsed.Positionals[0];
    private static ControlInstance Select(int? pid)
    {
        if (pid is int selected) return ControlInstanceRegistry.Read(selected) ?? throw new CtlUsageException($"No running Player instance with PID {selected}.");
        var instances = ControlInstanceRegistry.List();
        return instances.Length switch { 1 => instances[0], 0 => throw new CtlUsageException("No running Player instances."), _ => throw new CtlUsageException("More than one Player is running; use --pid.") };
    }

    private static void Write(TextWriter output, string command, JsonElement? result, bool json)
    {
        if (result is not { } value) { output.WriteLine("null"); return; }
        if (json) { output.WriteLine(value.GetRawText()); return; }
        if (command == "screenshot")
        {
            string size = value.TryGetProperty("width", out var width) && value.TryGetProperty("height", out var height) ? $"{width.GetInt32()}x{height.GetInt32()}" : "unknown size";
            string path = value.TryGetProperty("path", out var saved) ? saved.GetString() ?? "" : "";
            output.WriteLine("Screenshot: " + size + (path.Length == 0 ? " (use --path to save or --json for base64)" : "\nSaved: " + path)); return;
        }
        if (command == "status") { WriteStatus(output, value); return; }
        if (command is "scene" or "text" or "targets") { WriteScene(output, value, command); return; }
        if (command == "var-get") { WriteVariableGet(output, value); return; }
        if (command is "var-set" or "var-lock" or "var-unlock") { WriteMutation(output, value); return; }
        if (command == "locks") { WriteLocks(output, value); return; }
        if (command == "slots") { WriteSlots(output, value); return; }
        if (command == "snapshot") { WriteSnapshots(output, value); return; }
        if (command is "history" or "logs") { WriteEntries(output, value, command); return; }
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
        {
            WriteRows(output, value, rows);
            return;
        }
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("reply", out var reply)) { output.WriteLine(reply.GetString()); return; }
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("message", out var message)) { output.WriteLine(message.GetString()); return; }
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("ok", out var ok)) { output.WriteLine(ok.GetBoolean() ? "OK" : "Failed"); return; }
        output.WriteLine("Completed.");
    }

    private static void WriteStatus(TextWriter output, JsonElement value)
    {
        output.WriteLine("State: " + Text(value, "state", "unknown"));
        output.WriteLine("Location: " + Text(value, "location", "-"));
        output.WriteLine($"Paused: {Bool(value, "paused")}  Read-only: {Bool(value, "readOnly")}  Waiting for input: {Bool(value, "waitingForInput")}");
        output.WriteLine($"Size: {Int(value, "width")}x{Int(value, "height")}  Game time: {Long(value, "gameTimeMs")} ms  Instructions: {Long(value, "instructionCount")}");
    }

    private static void WriteScene(TextWriter output, JsonElement value, string command)
    {
        if (command is "scene" or "text")
        {
            output.WriteLine("Text:");
            if (value.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.Array)
                foreach (var item in text.EnumerateArray()) output.WriteLine("  " + item.GetString());
        }
        if (command is "scene" or "targets")
        {
            output.WriteLine("Targets:");
            if (value.TryGetProperty("targets", out var targets) && targets.ValueKind == JsonValueKind.Array)
                foreach (var target in targets.EnumerateArray()) output.WriteLine($"  {Text(target, "name", "")} [{Text(target, "type", "")}] {Bool(target, "enabled")}");
        }
    }

    private static void WriteRows(TextWriter output, JsonElement value, JsonElement rows)
    {
        output.WriteLine($"{Int(value, "total")} result(s), offset {Int(value, "offset")}" + (Bool(value, "hasMore") ? "; more available" : ""));
        foreach (var row in rows.EnumerateArray()) WriteVariableRow(output, row);
    }

    private static void WriteVariableGet(TextWriter output, JsonElement value)
    {
        WriteVariableRow(output, value);
        if (value.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array) WriteRows(output, value, rows);
    }

    private static void WriteVariableRow(TextWriter output, JsonElement row) =>
        output.WriteLine($"{Text(row, "address", ""),-28} {Text(row, "type", ""),-8} = {Text(row, "value", "")}" +
            (Bool(row, "locked") ? " [locked]" : "") + (Bool(row, "persistent") ? " [persistent]" : ""));

    private static void WriteMutation(TextWriter output, JsonElement value)
    {
        string address = Text(value, "address", "");
        string result = Text(value, "result", "completed");
        if (!value.TryGetProperty("value", out _))
        {
            output.WriteLine(address.Length == 0 ? result : $"{address}: {result}");
            return;
        }
        output.WriteLine($"{address}: {Text(value, "value", "")} ({result})");
    }

    private static void WriteLocks(TextWriter output, JsonElement value)
    {
        if (!value.TryGetProperty("locks", out var locks) || locks.GetArrayLength() == 0) { output.WriteLine("No locks."); return; }
        foreach (var item in locks.EnumerateArray()) output.WriteLine($"{Text(item, "address", "")} = {Text(item, "value", "")} [{Text(item, "category", "")}] blocked={Long(item, "blocked")}");
    }

    private static void WriteSlots(TextWriter output, JsonElement value)
    {
        if (!value.TryGetProperty("slots", out var slots) || slots.GetArrayLength() == 0) { output.WriteLine("No save slots."); return; }
        foreach (var item in slots.EnumerateArray()) output.WriteLine($"{Int(item, "slot")}: {Text(item, "title", "")}");
    }

    private static void WriteSnapshots(TextWriter output, JsonElement value)
    {
        if (value.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
        {
            output.WriteLine(message.GetString());
            return;
        }
        if (!value.TryGetProperty("snapshots", out var snapshots) || snapshots.GetArrayLength() == 0) { output.WriteLine("No snapshots."); return; }
        foreach (var item in snapshots.EnumerateArray()) output.WriteLine($"{Text(item, "id", "")}  {Text(item, "text", "")}  {Text(item, "reason", "")}");
    }

    private static void WriteEntries(TextWriter output, JsonElement value, string command)
    {
        if (!value.TryGetProperty("entries", out var entries) || entries.GetArrayLength() == 0) { output.WriteLine("No entries."); return; }
        foreach (var item in entries.EnumerateArray())
            output.WriteLine(command == "logs" ? $"{Text(item, "level", "")} {Text(item, "source", "")}: {Text(item, "message", "")}" :
                $"{Text(item, "group", "")} {Text(item, "text", "")} ({Text(item, "script", "")})");
    }

    private static string Text(JsonElement value, string property, string fallback) => value.TryGetProperty(property, out var node) && node.ValueKind == JsonValueKind.String ? node.GetString() ?? fallback : fallback;
    private static bool Bool(JsonElement value, string property) => value.TryGetProperty(property, out var node) && node.ValueKind == JsonValueKind.True;
    private static int Int(JsonElement value, string property) => value.TryGetProperty(property, out var node) && node.TryGetInt32(out int number) ? number : 0;
    private static long Long(JsonElement value, string property) => value.TryGetProperty(property, out var node) && node.TryGetInt64(out long number) ? number : 0L;

    private static void PrintHelp(TextWriter output, string? subcommand)
    {
        if (!string.IsNullOrWhiteSpace(subcommand)) { output.WriteLine(SubcommandHelp(subcommand)); return; }
        output.WriteLine("Usage: lmplayer ctl [--pid PID] [--timeout-ms MS] [--json] COMMAND [options]");
        output.WriteLine(); output.WriteLine("Player: status, scene, text, targets, history, pause, resume, step, advance, wait, screenshot, quit");
        output.WriteLine("Variables: vars, var-get, var-set, var-lock, var-unlock, locks");
        output.WriteLine("Input: click, move, drag, key, text-input"); output.WriteLine("Other: logs, slots, snapshot, cmd, list, launch");
        output.WriteLine(); output.WriteLine("Examples:"); output.WriteLine("  lmplayer ctl status --pid <pid>"); output.WriteLine("  lmplayer ctl vars --search status: --limit 20"); output.WriteLine("  lmplayer ctl var-set status:ClearFlag --value true");
    }

    private static string SubcommandHelp(string command) => command.ToLowerInvariant() switch
    {
        "list" => "Usage: lmplayer ctl list [--json]",
        "launch" => "Usage: lmplayer ctl launch GAME [--hidden] [--readonly] [--mcp] [--mcp-http] [--mcp-http-port N]",
        "status" => "Usage: lmplayer ctl status",
        "scene" => "Usage: lmplayer ctl scene",
        "text" => "Usage: lmplayer ctl text",
        "targets" => "Usage: lmplayer ctl targets",
        "history" => "Usage: lmplayer ctl history",
        "pause" => "Usage: lmplayer ctl pause",
        "resume" => "Usage: lmplayer ctl resume",
        "step" => "Usage: lmplayer ctl step [--frames N]",
        "advance" => "Usage: lmplayer ctl advance",
        "vars" => "Usage: lmplayer ctl vars [SEARCH] [--search S] [--category|--scope C] [--type T] [--match name|value|both] [--parent ADDR] [--offset N] [--limit N]",
        "var-get" => "Usage: lmplayer ctl var-get ADDRESS [--offset N] [--limit N]", "var-set" => "Usage: lmplayer ctl var-set ADDRESS [VALUE] [--value VALUE]",
        "var-lock" => "Usage: lmplayer ctl var-lock ADDRESS [VALUE] [--value VALUE]", "var-unlock" => "Usage: lmplayer ctl var-unlock ADDRESS (or all)",
        "locks" => "Usage: lmplayer ctl locks",
        "click" => "Usage: lmplayer ctl click [TARGET] [--target T] [--index N] [--prefix P] [--x X --y Y] [--button left|right]",
        "move" => "Usage: lmplayer ctl move [TARGET] [--target T] [--index N] [--prefix P] [--x X --y Y]",
        "drag" => "Usage: lmplayer ctl drag [TARGET] [--target T] [--x X --y Y] [--to-x X --to-y Y] [--fraction F]",
        "key" => "Usage: lmplayer ctl key KEY",
        "text-input" => "Usage: lmplayer ctl text-input TEXT",
        "logs" => "Usage: lmplayer ctl logs [--level L] [--source S] [--limit N]",
        "slots" => "Usage: lmplayer ctl slots [--max-slot N]",
        "snapshot" => "Usage: lmplayer ctl snapshot [list|save|restore ID|delete ID]",
        "cmd" => "Usage: lmplayer ctl cmd COMMAND...",
        "wait" => "Usage: lmplayer ctl wait [--text T] [--target NAME] [--menu [NAME]] [--ms N] [--timeout-ms N]",
        "screenshot" => "Usage: lmplayer ctl screenshot [--path FILE] [--max-width N]",
        "quit" => "Usage: lmplayer ctl quit", _ => "Run 'lmplayer ctl --help' for the command list."
    };

    internal static string? FindPlayer()
    {
        return FindPlayer(AppContext.BaseDirectory);
    }

    internal static string? FindPlayer(string baseDir)
    {
        string[] names = OperatingSystem.IsWindows() ? ["LiveMaker.Player.exe", "LiveMaker.Player"] : ["LiveMaker.Player"];
        var direct = new List<string>();
        foreach (string name in names)
        {
            direct.Add(Path.Combine(baseDir, name)); direct.Add(Path.GetFullPath(Path.Combine(baseDir, "..", name)));
            direct.Add(Path.GetFullPath(Path.Combine(baseDir, "..", "LiveMaker.Player", name)));
        }
        var directory = new DirectoryInfo(baseDir);
        for (int depth = 0; directory is not null && depth++ < 10; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "LiveMakerPlayer.slnx")))
                foreach (string configuration in new[] { "Debug", "Release" })
                    direct.Add(Path.Combine(directory.FullName, "src", "LiveMaker.Player", "bin", configuration, "net10.0", names[0]));
        }
        return direct.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    }

    private static JsonObject Empty() => new();
    private static JsonObject Object(params (string Name, object? Value)[] properties)
    {
        var value = new JsonObject(); foreach (var property in properties) Put(value, property.Name, property.Value); return value;
    }
    private static void Put(JsonObject target, string name, object? value) => target[name] = value switch
    {
        null => null, JsonNode node => node, int integer => integer, double number => number, bool boolean => boolean, _ => value.ToString()
    };
    private static int Int(string[] values, ref int index, string option) => ++index < values.Length ? ParseInteger(values[index], option) : throw new CtlUsageException("Expected an integer after " + option + ".");
    private static int ParseInteger(string value, string option) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : throw new CtlUsageException(option + " expects an integer.");
    private static double ParseDouble(string value, string option) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result) && double.IsFinite(result) ? result : throw new CtlUsageException(option + " expects a finite number.");
    private static bool ParseBool(string value, string option) => bool.TryParse(value, out bool result) ? result : throw new CtlUsageException(option + " expects true or false.");

    private sealed record Invocation(string Method, JsonObject Parameters);
    private sealed record ParsedGlobal(int? Pid, int TimeoutMs, bool Json, bool Help, string[] Rest);
    private sealed record ParsedSub(string[] Positionals, Dictionary<string, string?> Values, HashSet<string> Flags);
    private sealed class CtlUsageException(string message) : Exception(message);
    private sealed class SyncClient(ControlInstance instance, string client) : IDisposable
    {
        private readonly ControlIpcClient inner = new(instance, client);
        public ControlIpcResponse Request(string method, JsonObject parameters, int timeoutMs) => inner.Request(method, parameters, new CancellationTokenSource(timeoutMs).Token);
        public void Dispose() => inner.Dispose();
    }
}
