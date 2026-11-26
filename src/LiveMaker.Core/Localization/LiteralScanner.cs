using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Localization;

/// <summary>Names relative to the VFS mount, including extensionless references. Never infer a path from a slash alone.</summary>
public sealed class LiteralResources
{
    private readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase), scriptStems = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> previewMenus = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> previewNames = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Prefix, string Extension), bool> filePatterns = [];
    public LiteralResources(IEnumerable<string> resourcePaths) : this(resourcePaths, null, null, null) { }
    public static LiteralResources FromGame(GameFileSystem files, Encoding encoding, LocalizationReport? report = null) =>
        new(files.EnumerateResourcePaths(), path => files.OpenRead(path), encoding, report);
    internal LiteralResources(IEnumerable<string> resourcePaths, Func<string, Stream?>? open, Encoding? encoding, LocalizationReport? report)
    {
        foreach (var resource in resourcePaths)
        {
            var path = resource.Replace('\\', '/');
            if (path.StartsWith("translations/", StringComparison.OrdinalIgnoreCase)) continue;
            paths.Add(path);
            var extension = Path.GetExtension(path);
            if (extension.Length == 0) continue;
            extensions.Add(extension);
            (extension.Equals(".lsb", StringComparison.OrdinalIgnoreCase) && !path.Contains('/', StringComparison.Ordinal) ? scriptStems : paths).Add(path[..^extension.Length]);
            if (open is null || !extension.Equals(".lpm", StringComparison.OrdinalIgnoreCase) || previewMenus.ContainsKey(path)) continue;
            try
            {
                using var input = open(path);
                if (input is null) continue;
                using var bytes = new MemoryStream(); input.CopyTo(bytes);
                var keys = LpmReader.Read(bytes.ToArray(), encoding).Buttons.Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
                previewMenus.Add(path, keys); previewNames.UnionWith(keys);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or System.Xml.XmlException or ArgumentException)
            { report?.Warn("literal-lpm", path, null, ex.Message); }
        }
    }

    internal bool IsScriptStem(string text) => scriptStems.Contains(text);

    internal bool MatchesFilename(string prefix, string extension)
    {
        string path = prefix.Replace('\\', '/');
        if (!path.Contains('/', StringComparison.Ordinal) || !extensions.Contains(extension)) return false;
        if (!filePatterns.TryGetValue((path, extension), out var found))
            filePatterns[(path, extension)] = found = paths.Any(p => p.StartsWith(path, StringComparison.OrdinalIgnoreCase) && p.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
        return found;
    }

    // A label-delimited preview selection can use the same word as a separate text menu. Only the
    // LPM's actual button names are identifiers here (including its hide/disable list and result tests).
    internal Dictionary<int, HashSet<string>> PreviewSelectionKeys(LsbScript script)
    {
        var result = new Dictionary<int, HashSet<string>>();
        if (previewMenus.Count == 0) return result;
        HashSet<string>? keys = null; int first = 0; bool previewControls = false;
        for (int i = 0; i <= script.Commands.Count; i++)
        {
            if (i == script.Commands.Count || script.Commands[i].Type == CommandType.Label)
            {
                var known = keys ?? (previewControls ? previewNames : null);
                if (known is not null) for (int j = first; j < i; j++) result.Add(j, known);
                keys = null; first = i; previewControls = false;
                if (i == script.Commands.Count) break;
            }
            var c = script.Commands[i];
            // The manual's GetSelected/SetSelected/GetGroupIndex address preview buttons, not
            // plain text choices. Template callback/permission blocks use these without a file operand.
            if (!previewControls && c.Expressions().Any(e => e.Operations.Any(o => o.Function is CalcFunction.GetSelected or CalcFunction.SetSelected or CalcFunction.GetGroupIndex)))
                previewControls = true;
            IEnumerable<LiveParser> sources = c.Type switch
            {
                CommandType.PrevMenuNew => c.Components.Where(p => p.Property == PropertyType.PR_SOURCE).Select(p => p.Expression),
                CommandType.Call when c.Arguments.GetValueOrDefault("Params") is List<LiveParser> args => args,
                _ => []
            };
            foreach (var e in sources)
                if (LiteralAssignments.Result(e) is Operand.String s && previewMenus.TryGetValue(s.Value.Text.Replace('\\', '/'), out var buttons))
                    (keys ??= new(StringComparer.Ordinal)).UnionWith(buttons);
        }
        return result;
    }

    internal LiteralRole Classify(string text, LiteralRole role)
    {
        if (!role.Allowed()) return role;
        if (!text.EnumerateRunes().Any(Rune.IsLetter)) return LiteralRole.NonText;
        var path = text.Replace('\\', '/');
        if (paths.Contains(path) || extensions.Contains(Path.GetExtension(path)) || scriptStems.Contains(path) && role is not (LiteralRole.Menu or LiteralRole.Compare)
            || path.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || path.StartsWith("save:", StringComparison.OrdinalIgnoreCase)
            || path.Contains(".lsb:", StringComparison.OrdinalIgnoreCase) || path.Contains(".lsc:", StringComparison.OrdinalIgnoreCase)
            || path.Contains('/', StringComparison.Ordinal) && Path.HasExtension(path) || path.StartsWith('/') || path.EndsWith('/') || path.StartsWith('.') && Path.GetExtension(path) == path)
            return LiteralRole.Resource;
        if (text.Contains('\x01', StringComparison.Ordinal)) return LiteralRole.ObjectName; // packed list of object names
        if (Enum.TryParse<PropertyType>(text, out var id) && text == id.ToString()) return LiteralRole.PropertyName;
        if (role is LiteralRole.Param or LiteralRole.Assign && text.Contains(',', StringComparison.Ordinal))
        {
            // Template dialog calls pack expression/variable references, numbers and empty fields in one argument.
            // These are not a single translatable message. Preserve prose containing an ordinary comma.
            var fields = text.Split(',');
            if (fields.Any(f => f.Length == 0 || f.StartsWith("__", StringComparison.Ordinal) || f.Contains('[', StringComparison.Ordinal) || f.All(char.IsAsciiDigit))
                || fields.All(f => f.Length > 0 && f.All(c => char.IsAsciiLetterUpper(c) || c == '_'))
                || fields.Length > 2 && fields.All(f => f.All(c => char.IsLetterOrDigit(c) || c == '_'))) return LiteralRole.Code;
        }
        return role;
    }
}

internal sealed record LiteralSite(LiteralPosition Position, LsbString Value, LiteralRole Role);

internal static class LiteralScanner
{
    // Follow prefix ++ dynamic ++ ".ext" through compiler copies. Protect the source operand
    // only if an actual VFS path matches both ends of this same constructed name.
    internal static IEnumerable<LsbString> FilenamePrefixes(LsbScript script, LiteralResources resources)
    {
        foreach (var e in script.Commands.SelectMany(c => c.Expressions()))
        {
            if (!e.Operations.Any(o => o.Operator == OperatorType.Concat) ||
                !e.Operations.Any(o => o.Operands.Any(a => a is Operand.String s && s.Value.Text.StartsWith('.')))) continue;
            var fragments = new Dictionary<string, (LsbString? First, LsbString? Last)>(StringComparer.Ordinal);
            (LsbString? First, LsbString? Last) Parts(Operand arg) => arg switch
            {
                Operand.String s => (s.Value, s.Value), Operand.Variable v => fragments.GetValueOrDefault(v.Name.Text), _ => default
            };
            foreach (var op in e.Operations)
            {
                (LsbString? First, LsbString? Last) result = default;
                if (op.Operator == OperatorType.Assign && op.Operands.Count == 1) result = Parts(op.Operands[0]);
                else if (op.Operator == OperatorType.Concat && op.Operands.Count == 2)
                {
                    result = (Parts(op.Operands[0]).First, Parts(op.Operands[1]).Last);
                    if (result is ({ } prefix, { } suffix) && resources.MatchesFilename(prefix.Text, suffix.Text)) yield return prefix;
                }
                if (op.Result.Text.StartsWith("____", StringComparison.Ordinal)) fragments[op.Result.Text] = result;
            }
        }
    }

    private enum ExternalInput { None, Parameter, Tag }

    // Parameters and PR_TAG are input to script protocols. A parameter may have a matching
    // translated producer elsewhere. PR_TAG itself is never translated, so comparisons must agree.
    internal static (HashSet<string> Parameters, HashSet<LsbString> Tags) ExternalComparisons(LsbScript script)
    {
        var parameters = new HashSet<string>(StringComparer.Ordinal); var tags = new HashSet<LsbString>();
        var locals = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var tagLocals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in script.Commands)
        {
            if (c.Type == CommandType.Label) { locals.Clear(); tagLocals.Clear(); }
            if (c.Type is CommandType.VarNew or CommandType.VarDel)
            {
                var name = c.Get<LsbString>("Name").Text;
                if (c.Type == CommandType.VarNew && c.Get<byte>("Scope") == (byte)VariableScope.Local) locals.Add(name); else locals.Remove(name);
                tagLocals.Remove(name);
            }
            foreach (var parser in c.Expressions())
            {
                if (tagLocals.Count == 0 && !parser.Operations.Any(o => o.Function == CalcFunction.GetProp || o.Operator == OperatorType.ArrayAccess && o.Operands.FirstOrDefault() is Operand.Variable { Name.Text: "@ParamStr" })) continue;
                var temporary = new Dictionary<string, ExternalInput>(StringComparer.Ordinal);
                var literals = new LiteralAssignments(keepPropertySymbols: true);
                ExternalInput Input(Operand operand) => operand is Operand.Variable v
                    ? temporary.GetValueOrDefault(v.Name.Text, tagLocals.Contains(v.Name.Text) ? ExternalInput.Tag : ExternalInput.None) : ExternalInput.None;
                foreach (var op in parser.Operations)
                {
                    if (op.Operator is OperatorType.Equal or OperatorType.NotEqual && op.Operands.Count == 2)
                        for (int i = 0; i < 2; i++)
                            if (literals.Resolve(op.Operands[i]) is Operand.String s)
                                switch (Input(op.Operands[1 - i]))
                                {
                                    case ExternalInput.Parameter: parameters.Add(s.Value.Text); break;
                                    case ExternalInput.Tag: tags.Add(s.Value); break;
                                }
                    var input = op.Operator switch
                    {
                        OperatorType.ArrayAccess when op.Operands.FirstOrDefault() is Operand.Variable { Name.Text: "@ParamStr" } => ExternalInput.Parameter,
                        OperatorType.Function when op.Function == CalcFunction.GetProp && op.Operands.Count == 2 &&
                            LiteralRoles.RuntimeProperty(literals.Resolve(op.Operands[1])) == PropertyType.PR_TAG => ExternalInput.Tag,
                        OperatorType.Assign when op.Operands.Count == 1 => Input(op.Operands[0]),
                        _ => ExternalInput.None
                    };
                    if (op.Result.Text.StartsWith("____", StringComparison.Ordinal)) temporary[op.Result.Text] = input;
                    else if (locals.Contains(op.Result.Text))
                    {
                        if (input == ExternalInput.Tag) tagLocals.Add(op.Result.Text); else tagLocals.Remove(op.Result.Text);
                    }
                    literals.Observe(op);
                }
            }
            if (c.Type == CommandType.GetProp && c.Get<LsbString>("VarName").Text is { } target && locals.Contains(target))
            {
                if (LiteralRoles.RuntimeProperty(LiteralAssignments.Result(c.Get<LiveParser>("ObjProp"), keepPropertySymbols: true)) == PropertyType.PR_TAG) tagLocals.Add(target);
                else tagLocals.Remove(target);
            }
        }
        return (parameters, tags);
    }

    // Include literal names routed through a user variable or a script-call parameter. A variable-name lookup
    // does NOT declare a global exclusion: e.g. the same word may legitimately name an inventory item.
    internal static IEnumerable<string> ObjectNames(LsbScript script)
    {
        foreach (var c in script.Commands)
            foreach (var (_, e, role) in Expressions(c))
            {
                if (role is LiteralRole.ObjectName or LiteralRole.EventName && LiteralAssignments.Result(e) is Operand.String s)
                    yield return s.Value.Text;
                if (!e.Operations.Any(o => o.Function.HasValue)) continue;
                var tracker = new LiteralAssignments();
                foreach (var op in e.Operations)
                {
                    if (op.Function is { } f)
                        for (int k = 0; k < op.Operands.Count; k++)
                            if (LiteralRoles.Parameter(f, k, LiteralRole.Other, null) == LiteralRole.ObjectName && tracker.Resolve(op.Operands[k]) is Operand.String obj)
                                yield return obj.Value.Text;
                    tracker.Observe(op);
                }
            }
    }

    internal static IEnumerable<string> EventSymbols(LsbScript script)
    {
        foreach (var c in script.Commands)
        {
            if (c.Fields.GetValueOrDefault("Text") is DeferredWord deferred)
            {
                foreach (string name in deferred.EventNames()) yield return name;
            }
            else if (c.Text is { } text)
                foreach (var ev in text.Glyphs.OfType<EventGlyph>()) if (ev.Name.Length > 0) yield return ev.Name;
            foreach (var (_, e, _) in Expressions(c))
            {
                // The official template passes opcode/mode tokens via @ParamStr and dispatches user events
                // through __ユーザーイベント. These comparisons may implement verbs not emitted in this game.
                bool parameter = e.Operations.Any(o => o.Operator == OperatorType.ArrayAccess && o.Operands.FirstOrDefault() is Operand.Variable { Name.Text: "@ParamStr" });
                bool channel = e.Operations.Any(o => o.Result.Text == "__ユーザーイベント" || o.Operands.Any(a => a is Operand.Variable { Name.Text: "__ユーザーイベント" }));
                if (!parameter && !channel) continue;
                var tracker = new LiteralAssignments();
                foreach (var op in e.Operations)
                {
                    if (op.Operator is OperatorType.Equal or OperatorType.NotEqual || op.Result.Text == "__ユーザーイベント")
                        foreach (var arg in op.Operands)
                            if (tracker.Resolve(arg) is Operand.String s && (channel || s.Value.Text.Length > 0 &&
                                s.Value.Text.All(c => char.IsAsciiLetterUpper(c) || c == '_' || char.IsAsciiDigit(c)))) yield return s.Value.Text;
                    tracker.Observe(op);
                }
            }
        }
    }

    internal static IEnumerable<LiteralSite> Scan(LsbScript script, string path, LiteralResources resources)
    {
        for (int i = 0; i < script.Commands.Count; i++)
        {
            var c = script.Commands[i];
            foreach (var (slot, parser, role) in Expressions(c))
                foreach (var (op, arg, text, use) in Operands(parser, role))
                {
                    var actual = resources.Classify(text.Text, use);
                    yield return new(new(path, i, c.LineNumber, slot, op, arg, actual.ToString().ToLowerInvariant()), text, actual);
                }
        }
    }

    private static IEnumerable<(string, LiveParser, LiteralRole)> Expressions(LsbCommand c)
    {
        foreach (var p in c.Components)
            yield return (p.Property.ToString(), p.Expression,
                p.Property == PropertyType.PR_TEXT && LiteralAssignments.Result(p.Expression) is Operand.String ? LiteralRole.StaticText : LiteralRoles.Property(p.Property));
        foreach (var (slot, value) in c.Fields)
        {
            if (value is LiveParser parser)
            {
                var role = slot switch
                {
                    "ObjName" or "Target" or "Name" or "FormatName" => LiteralRole.ObjectName,
                    "ObjProp" => LiteralRole.PropertyName,
                    "Source" => LiteralRole.Resource,
                    "Value" when c.Type == CommandType.SetProp => SetPropertyRole(c.Get<LiveParser>("ObjProp"), parser),
                    "InitVal" => LiteralRole.Assign, "Caption" => LiteralRole.Property,
                    _ => LiteralRole.Other
                };
                yield return (slot, parser, role);
            }
            else if (value is List<LiveParser> list)
                for (int n = 0; n < list.Count; n++) yield return ($"{slot}[{n}]", list[n], slot switch
                {
                    "Params" => LiteralRole.Param, "Targets" => LiteralRole.ObjectName, _ => LiteralRole.NonText
                });
            else if (value is TpWord word)
                for (int n = 0; n < word.Glyphs.Count; n++)
                    if (word.Glyphs[n] is VariableGlyph { CompiledExpression: { } compiled }) yield return ($"{slot}[{n}]", compiled, LiteralRole.Other);
        }
    }

    private static LiteralRole SetPropertyRole(LiveParser property, LiveParser value)
    {
        var p = LiteralAssignments.Result(property, keepPropertySymbols: true);
        // Mirror the existing per-script extractor's anchor exactly; native numeric IDs are zero based.
        if (CatalogText(p) && LiteralAssignments.Result(value) is Operand.String) return LiteralRole.StaticText;
        return LiteralRoles.Property(LiteralRoles.RuntimeProperty(p));
    }

    private static bool CatalogText(Operand? id) => id is Operand.Integer { Value: (int)PropertyType.PR_TEXT } or Operand.Variable { Name.Text: "PR_TEXT" };

    // Trace three-address operands backwards through assignments/concatenation. A definition kills the
    // preceding definition of the same temporary. Two different strings in one expression can have opposite roles.
    private static IEnumerable<(int, int, LsbString, LiteralRole)> Operands(LiveParser e, LiteralRole output)
    {
        if (!e.Operations.Any(op => op.Operands.Any(a => a is Operand.String))) yield break;
        var properties = new Dictionary<int, (Operand? Id, bool Covered)>();
        var tracker = new LiteralAssignments(keepPropertySymbols: true);
        for (int i = 0; i < e.Operations.Count; i++)
        {
            var op = e.Operations[i];
            if (op.Function is CalcFunction.SetProp or CalcFunction.SetCinemaProp)
            {
                int n = op.Function == CalcFunction.SetProp ? 1 : 2;
                if (op.Operands.Count > n)
                {
                    var raw = op.Operands[n]; var resolved = tracker.Resolve(raw);
                    properties[i] = (raw is Operand.Variable v && !v.Name.Text.StartsWith("____", StringComparison.Ordinal) ? raw : resolved,
                        op.Function == CalcFunction.SetProp && CatalogText(resolved)
                        && op.Operands.Count == 3 && tracker.Resolve(op.Operands[2]) is Operand.String);
                }
            }
            tracker.Observe(op);
        }
        var uses = new Dictionary<string, LiteralRole>(StringComparer.OrdinalIgnoreCase);
        var found = new List<(int, int, LsbString, LiteralRole)>();
        for (int i = e.Operations.Count - 1; i >= 0; i--)
        {
            var op = e.Operations[i];
            uses.Remove(op.Result.Text, out var role);
            if (i == e.Operations.Count - 1) role = role.Merge(output);
            if ((op.Operator == OperatorType.Assign && !op.Result.Text.StartsWith("____", StringComparison.Ordinal))
                || op.Result.Text.StartsWith("____d_", StringComparison.Ordinal)) role = role.Merge(LiteralRole.Assign);
            var prop = properties.GetValueOrDefault(i);
            for (int k = op.Operands.Count - 1; k >= 0; k--)
            {
                var use = op.Operator switch
                {
                    OperatorType.Function when k == 2 && prop.Covered => LiteralRole.StaticText,
                    OperatorType.Function when op.Function is CalcFunction.AddArray or CalcFunction.InsertArray && k == op.Operands.Count - 1
                        && op.Operands[0] is not Operand.Variable { Name.Text: "_tmp" } => LiteralRole.Assign,
                    OperatorType.Function => LiteralRoles.Parameter(op.Function, k, role, prop.Id),
                    OperatorType.Equal or OperatorType.NotEqual or OperatorType.Greater or OperatorType.GreaterOrEqual or OperatorType.Less or OperatorType.LessOrEqual =>
                        op.Operands.Any(a => a is Operand.Variable { Name.Text: "@Sender" }) ? LiteralRole.ObjectName : LiteralRole.Compare,
                    OperatorType.Assign or OperatorType.None or OperatorType.Concat or OperatorType.Plus => role,
                    _ => LiteralRole.NonText
                };
                switch (op.Operands[k])
                {
                    case Operand.String s: found.Add((i, k, s.Value, use)); break;
                    case Operand.Variable v: uses[v.Name.Text] = uses.GetValueOrDefault(v.Name.Text).Merge(use); break;
                }
            }
        }
        for (int n = found.Count - 1; n >= 0; n--) yield return found[n];
    }
}
