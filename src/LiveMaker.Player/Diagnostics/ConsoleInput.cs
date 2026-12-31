using System.Globalization;
using System.Text;

namespace LiveMaker.Player.Diagnostics;

internal sealed class ConsoleHistory
{
    private readonly List<string> entries = [];
    private int index;
    private string draft = "";

    public void Remember(string text)
    {
        if (entries.Count == 0 || entries[^1] != text)
        {
            if (entries.Count == 200) entries.RemoveAt(0);
            entries.Add(text);
        }
        index = entries.Count; draft = "";
    }

    public string Browse(string current, int direction)
    {
        if (index == entries.Count) draft = current;
        index = Math.Clamp(index + direction, 0, entries.Count);
        return index == entries.Count ? draft : entries[index];
    }
}

/// <summary>Ranges are UTF-16 edit positions. The prefix may be an unfinished quoted argument.</summary>
internal sealed record CompletionWord(string Text, string Command, int Index, int Start, int End, string Prefix)
{
    public bool IsDynamic => Index == 1 && Command is "language" or "font" or "get" or "set" or "find" ||
        Index == 2 && Command == "assets" && Text[..Start].TrimEnd().EndsWith(" remove", StringComparison.OrdinalIgnoreCase) ||
        Index == 2 && (Command == "language" && Text[..Start].TrimEnd().EndsWith("remove", StringComparison.OrdinalIgnoreCase) ||
            Command == "snapshot" && (Text[..Start].TrimEnd().EndsWith(" restore", StringComparison.OrdinalIgnoreCase) ||
                Text[..Start].TrimEnd().EndsWith(" delete", StringComparison.OrdinalIgnoreCase) || Text[..Start].TrimEnd().EndsWith(" note", StringComparison.OrdinalIgnoreCase)));

    public static CompletionWord At(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        string command = ""; int index = 0;
        for (int i = 0; i < text.Length; index++)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (caret < i || i == text.Length) break;
            int start = i; bool quoted = false;
            while (i < text.Length && (quoted || !char.IsWhiteSpace(text[i])))
            {
                if (text[i] == '"') quoted = !quoted;
                else if (quoted && text[i] == '\\' && i + 1 < text.Length && text[i + 1] is '"' or '\\') i++;
                i++;
            }
            if (index == 0) command = Decode(text.AsSpan(start, i - start)).ToLowerInvariant();
            if (caret <= i) return new(text, command, index, start, i, Decode(text.AsSpan(start, caret - start)));
        }
        return new(text, command, index, caret, caret, "");
    }

    private static string Decode(ReadOnlySpan<char> text)
    {
        var result = new StringBuilder(); bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') { quoted = !quoted; continue; }
            if (quoted && text[i] == '\\' && i + 1 < text.Length && text[i + 1] is '"' or '\\') i++;
            result.Append(text[i]);
        }
        return result.ToString();
    }

    internal static string Quote(string word, bool always = false) => always || word.Any(c => char.IsWhiteSpace(c) || c == '"')
        ? "\"" + word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"" : word;

    public string[] Candidates(IEnumerable<string>? dynamic = null)
    {
        IEnumerable<string> names = Index switch
        {
            0 => ConsoleHelp.Names,
            1 when Command == "help" => ConsoleHelp.Names,
            1 when Command == "theme" && OperatingSystem.IsWindows() => ["auto", "light", "dark"],
            1 when Command == "filter" => ["all", .. Enum.GetNames<LogSource>()],
            1 when Command == "snapshot" => ["save", "list", "note", "restore", "delete"],
            2 when Command == "snapshot" && Text[..Start].TrimEnd().EndsWith(" list", StringComparison.OrdinalIgnoreCase) => ["all", "manual", "auto"],
            1 when Command == "language" => ["list", "next", "prev", "original", "add", "remove", "sources"],
            1 when Command == "fontscale" => ["reset", "+5", "-5"],
            1 when Command == "perf" => ["next", "off", "1", "2", "3", "record"],
            2 when Command == "perf" && Text[..Start].TrimEnd().EndsWith(" record", StringComparison.OrdinalIgnoreCase) => ["stop"],
            1 when Command == "cache" => ["32", "64", "128", "256", "512", "default", "image", "texture", "audio", "atlas", "idle", "edit"],
            1 when Command == "savedir" => ["edit", "mode", "game"],
            2 when Command == "savedir" && Text[..Start].TrimEnd().EndsWith(" mode", StringComparison.OrdinalIgnoreCase) => ["game-data", "player-data", "game-native"],
            2 when Command == "savedir" && Text[..Start].TrimEnd().EndsWith(" game", StringComparison.OrdinalIgnoreCase) => ["default", "game-data", "player-data", "game-native"],
            2 when Command == "cache" && Text[..Start].TrimEnd().EndsWith(" idle", StringComparison.OrdinalIgnoreCase) => ["10", "30", "60", "300", "off", "0"],
            1 when Command == "minimized" => ["on", "off"],
             1 when Command == "speed" => ["0.25", "0.5", "1", "2", "4", "8", "max", "edit"],
             1 when Command == "mute" => ["on", "off"],
             1 when Command == "volume" => ["0", "25", "50", "75", "100", "+10", "-10", "reset", "edit"],
            1 when Command == "agent" => ["status", "cli", "mcp", "http", "readonly"],
            2 when Command == "agent" && Text[..Start].TrimEnd() is var agentText &&
                (agentText.EndsWith(" cli", StringComparison.OrdinalIgnoreCase) || agentText.EndsWith(" mcp", StringComparison.OrdinalIgnoreCase) ||
                 agentText.EndsWith(" http", StringComparison.OrdinalIgnoreCase) || agentText.EndsWith(" readonly", StringComparison.OrdinalIgnoreCase)) => ["on", "off"],
            1 when Command == "assets" => ["list", "add", "remove", "clear"],
            1 when ConsoleHelp.Find(Command) is { Args: var args } && args.StartsWith('[') => args.Trim('[', ']').Split('|')
                .Where(s => s.Length > 0 && (s.All(char.IsAsciiLetterLower) || decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))),
            _ => []
        };
        var matches = names.Concat(dynamic ?? []).Where(s => s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return matches.Length == 0 && Index == 0 ? ConsoleHelp.Names.ToArray() : matches;
    }
}

internal sealed class CompletionCycle(CompletionWord word, string[] choices)
{
    public int Index { get; private set; } = -1;
    public (string Text, int Caret) Step(int direction)
    {
        if (Index < 0 && direction < 0) Index = 0;
        Index = ((Index + direction) % choices.Length + choices.Length) % choices.Length;
        string insert = CompletionWord.Quote(choices[Index]);
        return (string.Concat(word.Text.AsSpan(0, word.Start), insert, word.Text.AsSpan(word.End)), word.Start + insert.Length);
    }

    public string Hint(ConsoleLocale ui)
    {
        int first = Math.Max(0, Index - 7);
        return ui.Format(UiText.CHintCompletion, FormattableString.Invariant($"{Index + 1}/{choices.Length}")) + (first > 0 ? "… " : "") +
            string.Join("  ", choices.Skip(first).Take(8).Select((c, i) => i + first == Index ? "[" + c + "]" : c)) + (first + 8 < choices.Length ? " …" : "");
    }
}

/// <summary>Only immutable candidate arrays cross the port. Repeated tabs share even an in-flight request.</summary>
internal sealed class CompletionCache(Func<string, string, Task<string[]>> request, TimeProvider? clock = null)
{
    private readonly Dictionary<(string, string), (long Time, Task<string[]> Task)> cache = [];
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    public Task<string[]> Get(CompletionWord word)
    {
        if (word.Command == "snapshot") return request(word.Command, word.Prefix);
        long now = time.GetTimestamp();
        foreach (var item in cache.Where(e => e.Value.Task.IsCompleted && time.GetElapsedTime(e.Value.Time, now).TotalSeconds >= 2).ToArray()) cache.Remove(item.Key);
        var key = (word.Command, word.Prefix.ToUpperInvariant());
        if (!cache.TryGetValue(key, out var hit)) cache.Add(key, hit = (now, request(word.Command, word.Prefix)));
        return hit.Task;
    }
}

internal enum ConsoleHintKind { Normal, Warning, Error }
internal readonly record struct ConsoleHint(string Text, ConsoleHintKind Kind = ConsoleHintKind.Normal)
{
    public static ConsoleHint For(ConsoleLocale ui, string text, int caret, CompletionCycle? cycle = null, string? error = null)
    {
        if (error is not null) return new(error.Split(['\r', '\n'], 2)[0], ConsoleHintKind.Error);
        if (cycle is not null) return new(cycle.Hint(ui));
        string name = text.TrimStart().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (name.Length == 0) return new(ui[UiText.CHintEmpty]);
        if (ConsoleHelp.Find(name) is not { } cmd)
        {
            string matches = string.Join("  ", ConsoleHelp.Names.Where(n => n.StartsWith(name, StringComparison.OrdinalIgnoreCase)).Take(10));
            return matches.Length == 0 ? new(ui.Format(UiText.CHintUnknown, name), ConsoleHintKind.Warning) : new(ui.Format(UiText.CHintMatches, matches));
        }
        int argument = CompletionWord.At(text, caret).Index - 1;
        var args = cmd.Args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if ((uint)argument < args.Length) args[argument] = Highlight(args[argument]);
        return new(cmd.Name + (args.Length == 0 ? "" : " " + string.Join(' ', args)) + " — " + ui.Select(cmd.English, cmd.Chinese) +
            (cmd.Shortcut is not { } key ? "" : $" · {ui[UiText.Shortcut]} {key}"));
    }

    private static string Highlight(string argument)
    {
        int start = 0, end = argument.Length;
        while (start < end && argument[start] == '[') start++;
        while (start < end && argument[end - 1] == ']') end--;
        // Replace only the brackets around this argument; keep outer groups such as [NAME [OFFSET]].
        int pair = start > 0 && end < argument.Length ? 1 : 0;
        return argument[..(start - pair)] + "【" + argument[start..end] + "】" + argument[(end + pair)..];
    }
}
