using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using LiveMaker.Core.Formats.Lns;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Formats.Lsc;

/// <summary>Compiles editor XML v200 and LiveMakerB101–104 source into runtime LSB v117 IR.</summary>
public static class LscReader
{
    public static LsbScript Read(ReadOnlyMemory<byte> data, LmEncoding? encoding = null, LprProject? project = null)
    {
        encoding ??= new();
        List<XElement> source;
        byte paramType;
        Dictionary<CommandType, HashSet<PropertyType>>? parameterMasks = null;
        if (data.Span.StartsWith("LiveMaker"u8)) source = ReadText(encoding.DecodeText(data.Span), encoding, out paramType, out parameterMasks);
        else
        {
            using var stream = new MemoryStream(data.ToArray(), writable: false);
            // Native XML uses numeric references for C0 separators. Keep them without enabling DTDs.
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { CheckCharacters = false, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo).Root;
            if (root?.Name != "Page" || (string?)root.Element("Version") != "200") throw new InvalidDataException("Expected LSC XML Page version 200.");
            paramType = ReadParamType((string?)root.Element("ParamType"));
            source = root.Element("Command")?.Elements("Item").ToList() ?? throw new InvalidDataException("Missing LSC Command list.");
            if (root.Element("Param") is { } parameterTable)
                parameterMasks = parameterTable.Elements().ToDictionary(mask => ParseCommand(mask.Name.LocalName),
                    mask => mask.Elements().Where(e => e.Value.Trim() == "1").Select(e => Property(e.Name.LocalName)).ToHashSet());
        }
        return Compile(source, new(project?.Constants), project?.Tags, paramType, parameterMasks);
    }

    private static byte ReadParamType(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 1;
        if (byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte value)) return value;
        throw new InvalidDataException("Invalid LSC ParamType byte.");
    }

    private static List<XElement> ReadText(string text, LmEncoding encoding, out byte paramType,
        out Dictionary<CommandType, HashSet<PropertyType>> parameterMasks)
    {
        var lines = Regex.Replace(text, @"\r+\n|\r", "\n", RegexOptions.CultureInvariant).Split('\n');
        if (!lines[0].StartsWith("LiveMakerB", StringComparison.Ordinal) || !int.TryParse(lines[0].AsSpan(10), CultureInfo.InvariantCulture, out var version) || version is < 101 or > 104)
            throw new InvalidDataException("Unsupported text LSC version (expected LiveMakerB101–104).");
        var maskStart = version >= 104 ? 5 : 4;
        if (lines.Length < maskStart || !int.TryParse(lines[maskStart - 1], CultureInfo.InvariantCulture, out var lastCommand) || lastCommand is < 0 or > 63)
            throw new InvalidDataException("Invalid text LSC parameter table.");
        paramType = ReadParamType(lines[1]);
        if (lines.Length < maskStart + lastCommand + 1) throw new InvalidDataException("Truncated text LSC parameter table.");
        parameterMasks = [];
        for (int type = 0; type <= lastCommand; type++)
        {
            string maskText = lines[maskStart + type];
            // B104 starts XOR encoding on the final mask row, before the first command.
            if (version == 104 && type == lastCommand)
                maskText = encoding.Decode(Convert.FromHexString(maskText).Select(b => (byte)(b ^ 0x77)).ToArray());
            var mask = maskText.Split('\t', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => (PropertyType)(int.Parse(p, CultureInfo.InvariantCulture) + 1)).ToHashSet();
            if (mask.Any(p => p == PropertyType.PR_NONE || !Enum.IsDefined(p))) throw new InvalidDataException("Invalid text LSC property ID.");
            parameterMasks.Add((CommandType)type, mask);
        }
        var result = new List<XElement>();
        for (var i = maskStart + lastCommand + 1; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            try
            {
                var bytes = Convert.FromHexString(lines[i]);
                for (var j = 0; j < bytes.Length; j++) bytes[j] ^= 0x77;
                var fields = encoding.Decode(bytes).Split('\t');
                if (fields.Length < 5) throw new InvalidDataException("Truncated source command.");
                var type = ParseCommand(fields[0]);
                var element = new XElement("Item", new XAttribute("Command", fields[0]), new XAttribute("Indent", fields[1]),
                    new XAttribute("Mute", fields[2]), new XAttribute("NotUpdate", fields[3]));
                var args = fields[5..];
                string[] names = type switch
                {
                    CommandType.Jump => ["Page", "Label", "Calc"],
                    CommandType.Call => ["Page", "Result", "Calc", "Params"],
                    CommandType.While => ["Init", "Calc", "Loop"],
                    CommandType.Break or CommandType.Continue => ["Calc"],
                    CommandType.GameSave => ["No", "Page", "Caption"],
                    CommandType.PCReset or CommandType.Reset => ["Page", "Label", "AllClear"],
                    CommandType.Flip => ["Wipe", "Time", "Reverse", "Act", "Targets", "Delete", "Param0", "Param1", "Source", "StopEvent"],
                    CommandType.TextIns => ["Text", "Target", "Hist", "Wait", "StopEvent"],
                    CommandType.Timer => ["Name", "OnNotify", "Delay", "Paused", "AutoScrap", "Tag"],
                    CommandType.Sound => ["Name", "Source", "Delay", "Paused", "Volume", "AutoRepeat", "AutoScrap", "Pan", "OnPlayEnd", "OnNotify", "RewindOnLoad", "Tag", "MuteOnLoad", "RepeatPos"],
                    CommandType.SaveCabinet or CommandType.LoadCabinet => ["Name", "Act", "Targets"],
                    _ => CommandSchema.Fields(type, 117).Select(f => f.Name).ToArray()
                };
                if (names.Contains("Components", StringComparer.Ordinal))
                    names = Enumerable.Range(1, args.Length).Select(n => ((PropertyType)n).ToString()).ToArray();
                if (args.Length > names.Length) throw new InvalidDataException($"Too many {type} parameters: {args.Length}.");
                for (var j = 0; j < args.Length; j++)
                {
                    if (names[j] is "Params" or "Targets") element.Add(new XElement(names[j], SplitArray(args[j]).Select(s => new XElement("Item", s))));
                    else element.Add(new XElement(names[j], args[j]));
                }
                if (type == CommandType.Flip) element.Add(new XElement("Param", new XElement("Item", Value(element, "Param0")), new XElement("Item", Value(element, "Param1"))));
                if (CommandSchema.Fields(type, 117).Any(f => f.Kind == FieldKind.Components))
                {
                    if ((int)type > lastCommand) throw new InvalidDataException($"Missing {type} component mask.");
                }
                result.Add(element);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidDataException)
            { throw new InvalidDataException($"Text LSC physical line {i + 1}: {ex.Message}", ex); }
        }
        return result;
    }

    private static IEnumerable<string> SplitArray(string text) => text.Length == 0 ? [] : text.Contains('\x02', StringComparison.Ordinal)
        ? text.Split('\x02') : EventGlyph.SplitParameters(text);

    private static LsbScript Compile(List<XElement> source, LscExpressionCompiler expressions, IReadOnlyDictionary<string, string>? tags, byte paramType,
        IReadOnlyDictionary<CommandType, HashSet<PropertyType>>? parameterMasks)
    {
        var script = new LsbScript { Version = 117, Format = LsbFileFormat.Utf8, ParamType = paramType };
        var loops = new Stack<(uint Indent, int Start, XElement Source, uint Line, List<LsbCommand> Breaks, List<LsbCommand> Continues)>();
        var conditionals = new Stack<bool>();
        uint? mutedIndent = null;
        void Add(LsbCommand command) { command.Index = script.Commands.Count; script.Commands.Add(command); }
        void CloseLoop()
        {
            var loop = loops.Pop();
            var tail = New(CommandType.WhileLoop, loop.Source, script.Commands.LastOrDefault()?.LineNumber ?? loop.Line);
            tail.NotUpdate = 0;
            tail.Arguments["Calc"] = expressions.Compile(Value(loop.Source, "Loop")); tail.Arguments["Start"] = (uint)loop.Start;
            foreach (var command in loop.Continues) command.Arguments["Start"] = (uint)script.Commands.Count;
            Add(tail);
            var end = (uint)script.Commands.Count;
            script.Commands[loop.Start].Arguments["End"] = end;
            foreach (var command in loop.Breaks) command.Arguments["End"] = end;
        }
        for (var line = 0; line < source.Count; line++)
        {
            var item = source[line]; var type = ParseCommand((string?)item.Attribute("Command") ?? "");
            var indent = Number((string?)item.Attribute("Indent"));
            // Editor preprocessor directives are marked Mute=1 even when active.
            if (type is CommandType.IFDEF or CommandType.IFNDEF)
            { conditionals.Push(expressions.IsDefined(Value(item, "Const")) == (type == CommandType.IFDEF)); continue; }
            if (type == CommandType.ENDIF)
            { if (!conditionals.TryPop(out _)) throw new InvalidDataException("Unmatched LSC ENDIF."); continue; }
            if (mutedIndent is { } mute && indent > mute) continue;
            mutedIndent = null;
            if (Number((string?)item.Attribute("Mute")) != 0) { if (type != CommandType.Comment) mutedIndent = indent; continue; }
            if (conditionals.Contains(false) || type == CommandType.Comment) continue;
            while (loops.Count > 0 && indent <= loops.Peek().Indent) CloseLoop();
            try
            {
                if (type == CommandType.While)
                {
                    var init = New(CommandType.WhileInit, item, (uint)line); init.NotUpdate = 0; init.Arguments["Calc"] = expressions.Compile(Value(item, "Init")); Add(init);
                    var start = New(CommandType.While, item, (uint)line); start.Arguments["Calc"] = expressions.Compile(Value(item, "Calc")); start.Arguments["End"] = 0U;
                    loops.Push((indent, script.Commands.Count, item, (uint)line, [], [])); Add(start); continue;
                }
                var command = New(type, item, (uint)line);
                foreach (var field in CommandSchema.Fields(type, 117))
                {
                    var value = Value(item, field.Name);
                    if (field.Name == "Page" && expressions.IsDefined(value)) value = expressions.EvaluateConstant(value).AsString();
                    switch (field.Kind)
                    {
                        case FieldKind.Components:
                            foreach (var child in item.Elements())
                                if (TryProperty(child.Name.LocalName, out var property)
                                    && (parameterMasks is null || parameterMasks.TryGetValue(type, out var enabled) && enabled.Contains(property)))
                                    command.Components.Add(new(property, expressions.Compile(child.Value)));
                            break;
                        case FieldKind.Expression: command.Arguments[field.Name] = expressions.Compile(value.Length == 0 && field.Name == "DifferenceOnly" ? "FALSE" : value); break;
                        case FieldKind.String: command.Arguments[field.Name] = Text(value); break;
                        case FieldKind.Byte: command.Arguments[field.Name] = checked((byte)Number(value)); break;
                        case FieldKind.UInt32: command.Arguments[field.Name] = 0U; break;
                        case FieldKind.Label:
                            var label = Value(item, "Label");
                            command.Arguments[field.Name] = new LabelReference(Text(value + (label.Length == 0 ? "" : ":" + label)), 0); break;
                        case FieldKind.Expressions: case FieldKind.Pair:
                            var array = item.Element(field.Name);
                            var values = (array?.HasElements == true ? array.Elements("Item").Select(x => x.Value) : SplitArray(array?.Value ?? ""))
                                .Select(expressions.Compile).ToList();
                            if (field.Kind == FieldKind.Pair) while (values.Count < 2) values.Add(new());
                            command.Arguments[field.Name] = values; break;
                        case FieldKind.Text: command.Arguments[field.Name] = LnsCompiler.Compile(value, tags); break;
                    }
                }
                if (type is CommandType.Break or CommandType.Continue)
                {
                    if (loops.Count == 0) throw new InvalidDataException($"{type} outside a loop.");
                    (type == CommandType.Break ? loops.Peek().Breaks : loops.Peek().Continues).Add(command);
                }
                Add(command);
            }
            catch (Exception ex) when (ex is FormatException or InvalidDataException or ArgumentException or Expressions.ExpressionLexException)
            { throw new InvalidDataException($"LSC command {line} ({type}): {ex.Message}", ex); }
        }
        while (loops.Count > 0) CloseLoop();
        if (conditionals.Count != 0) throw new InvalidDataException("Unclosed LSC IFDEF.");
        foreach (var command in script.Commands)
            if (command.Arguments.GetValueOrDefault("End") is uint end && end == script.Commands.Count) command.Arguments["End"] = uint.MaxValue;
        BuildMasks(script, parameterMasks);
        return script;
    }

    private static void BuildMasks(LsbScript script, IReadOnlyDictionary<CommandType, HashSet<PropertyType>>? parameterMasks)
    {
        script.ParameterStreamSize = (uint)(((int)Enum.GetValues<PropertyType>().Max() + 7) / 8);
        for (var i = 0; i < 64; i++)
        {
            var commands = script.Commands.Where(c => (int)c.Type == i).ToArray();
            // Explicit editor tables are authoritative, including unused rows and enabled empty properties.
            // Synthetic sources get the complete canonical row plus any explicitly authored extension properties.
            IEnumerable<PropertyType> enabled = parameterMasks is null
                ? NativeComponentProperties.ForCommand((CommandType)i).Concat(commands.SelectMany(c => c.Components).Select(c => c.Property))
                : parameterMasks.GetValueOrDefault((CommandType)i) ?? [];
            var properties = enabled.Distinct().Order().ToArray();
            var mask = new byte[script.ParameterStreamSize];
            foreach (var property in properties) { var bit = (int)property - 1; mask[bit / 8] |= (byte)(1 << (bit % 8)); }
            script.CommandParameterMasks.Add(mask);
            foreach (var command in commands)
            {
                var values = command.Components.ToDictionary(c => c.Property, c => c.Expression);
                command.Components.Clear(); command.Components.AddRange(properties.Select(p => new ComponentParameter(p, values.GetValueOrDefault(p) ?? new())));
            }
        }
    }

    private static bool TryProperty(string name, out PropertyType property)
    {
        var mapped = name switch
        {
            "Name" => "PR_NAME", "Source" => "PR_SOURCE", "Delay" => "PR_DELAY", "Paused" => "PR_PAUSED",
            "Volume" => "PR_VOLUME", "AutoRepeat" => "PR_REPEAT", "AutoScrap" => "PR_AUTOSCRAP", "Pan" => "PR_BALANCE",
            "OnPlayEnd" => "PR_ONPLAYEND", "OnNotify" => "PR_ONNOTIFY", "RewindOnLoad" => "PR_REWINDONLOAD",
            "Tag" => "PR_TAG", "MuteOnLoad" => "PR_MUTEONLOAD", "RepeatPos" => "PR_REPEATPOS",
            "PR_PARAM1" => "PR_PARAM", "PR_PADDINGRIGHT" => "PR_PADDING_RIGHT", _ => name
        };
        return Enum.TryParse(mapped, out property) && property != PropertyType.PR_NONE && Enum.IsDefined(property);
    }
    private static PropertyType Property(string name) => TryProperty(name, out var property) ? property : throw new InvalidDataException($"Unknown LSC property '{name}'.");
    private static CommandType ParseCommand(string name) => Enum.TryParse<CommandType>(name, out var type) && Enum.IsDefined(type)
        ? type : throw new InvalidDataException($"Unknown LSC command '{name}'.");
    private static LsbCommand New(CommandType type, XElement source, uint line) => new()
    { Type = type, Indent = Number((string?)source.Attribute("Indent")), NotUpdate = checked((byte)Number((string?)source.Attribute("NotUpdate"))), LineNumber = line };
    private static string Value(XElement item, string name) => item.Element(name)?.Value ?? "";
    private static uint Number(string? text) => string.IsNullOrEmpty(text) ? 0 : uint.Parse(text, CultureInfo.InvariantCulture);
    private static LsbString Text(string text) => LsbString.FromText(text, Encoding.UTF8);
}
