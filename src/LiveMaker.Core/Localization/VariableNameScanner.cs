using System.Text;
using LiveMaker.Core.Db;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Localization;

/// <summary>Collect declarations, not expression reads/writes. In particular a DB field belongs to one known table.</summary>
internal sealed class VariableNameScanner(ISurveyFileSource source, Encoding encoding, LocalizationReport report)
{
    private readonly Dictionary<VariableNameKey, List<VariableDeclaration>> declarations = [];
    private readonly Dictionary<string, List<DatabaseField>> headers = new(StringComparer.OrdinalIgnoreCase);

    private void Add(VariableNameKind kind, string? table, string name, VariableDeclaration declaration)
    {
        if (name.Length == 0 || kind == VariableNameKind.Variable && name.StartsWith('@')) return;
        var key = new VariableNameKey(kind, table, name);
        if (!declarations.TryGetValue(key, out var list)) declarations.Add(key, list = []);
        list.Add(declaration);
    }

    internal void AddProject(LpbProject project, string path)
    {
        foreach (var setting in project.SystemSettings)
            Add(VariableNameKind.Variable, null, setting.Name.Text, new(path, null, null, "status", setting.Value.Type.ToString()));
    }

    internal void AddScript(LsbScript script, string path)
    {
        string? active = null;
        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void ForgetActive() { active = null; created.Clear(); }
        for (int i = 0; i < script.Commands.Count; i++)
        {
            var c = script.Commands[i];
            if (c.Type == CommandType.VarNew)
            {
                if (MenuTemporaries(script.Commands, i)) { report.SkippedTemporaryDeclarations += 3; i += 2; ForgetActive(); continue; }
                var name = c.Get<LsbString>("Name").Text;
                if (CompilerRegister(name)) report.SkippedTemporaryDeclarations++;
                else Add(VariableNameKind.Variable, null, name, At(((VariableScope)c.Get<byte>("Scope")) switch
                    { VariableScope.Status => "status", VariableScope.Local => "local", VariableScope.AutoDestroy => "auto", VariableScope.Global => "global", _ => "unknown" },
                    ((OperandType)c.Get<byte>("Type")).ToString()));
            }

            // Only straight-line setup statements share a known active table. A jump, label,
            // callback, different branch or runtime Calc can select something else. Never run game code.
            bool straight = c.Type is CommandType.Calc or CommandType.Comment or CommandType.VarDel || c.Type == CommandType.VarNew &&
                !c.Get<LiveParser>("InitVal").Operations.Any(op => op.Function.HasValue);
            if (!straight || i > 0 && (c.Indent != script.Commands[i - 1].Indent || c.Mute != script.Commands[i - 1].Mute)) ForgetActive();
            foreach (var parser in c.Expressions())
            {
                if (!straight) ForgetActive();
                if (!parser.Operations.Any(o => o.Function is CalcFunction.DBCreateTable or CalcFunction.DBSetActive or CalcFunction.DBAddField
                    or CalcFunction.DBLoadTsvFile or CalcFunction.DBDeleteTable or CalcFunction.DBClearTable or CalcFunction.Calc)) continue;
                var literals = new LiteralAssignments();
                foreach (var op in parser.Operations)
                {
                    Operand? Arg(int n) => n < op.Operands.Count ? literals.Resolve(op.Operands[n]) ?? op.Operands[n] : null;
                    string? name = (Arg(0) as Operand.String)?.Value.Text;
                    switch (op.Function)
                    {
                        case CalcFunction.DBCreateTable:
                            active = string.IsNullOrEmpty(name) ? null : name;
                            if (active is not null)
                            {
                                created.Add(active);
                                Add(VariableNameKind.Table, null, active, At(Constant(Arg(1))?.AsBool() switch
                                    { true => "status", false => "global", null when op.Operands.Count < 2 => "global", _ => "unknown" }, "Table"));
                            }
                            break;
                        case CalcFunction.DBSetActive:
                            // A failed selection leaves the old table active. Bind only if creation was witnessed.
                            active = name is not null && created.TryGetValue(name, out var known) ? known : null; break;
                        case CalcFunction.DBDeleteTable: case CalcFunction.DBClearTable: case CalcFunction.Calc:
                            ForgetActive(); break;
                        case CalcFunction.DBAddField when active is not null && name is not null:
                            int? type = Constant(Arg(1))?.AsInt();
                            if (op.Operands.Count > 1 && type is not (< 1 or > 4) && Constant(Arg(2))?.AsInt() is not < 0)
                                Add(VariableNameKind.Field, active, name, At("table", type.HasValue ? ((OperandType)type.Value).ToString() : "unknown"));
                            break;
                        case CalcFunction.DBLoadTsvFile when active is not null && !string.IsNullOrEmpty(name):
                            AddHeader(active, name); break;
                    }
                    literals.Observe(op);
                }
            }
            if (!straight) ForgetActive();
            VariableDeclaration At(string scope, string type) => new(path, i, c.LineNumber, scope, type);
        }
    }

    private static LmValue? Constant(Operand? operand) => operand switch
    {
        Operand.Variable v => ExpressionConstants.TryGet(v.Name.Text, out var value) ? value : (LmValue?)null,
        null => null, _ => LmValue.FromOperand(operand)
    };

    private void AddHeader(string table, string path)
    {
        // mem:/save: may exist only during execution. Use the VM's header parser, never its data rows.
        if (path.Contains(':', StringComparison.Ordinal)) return;
        try
        {
            path = ScriptLocalization.NormalizePath(path);
            if (!headers.TryGetValue(path, out var fields))
            {
                headers[path] = fields = [];
                using var input = source.TryOpenResource(path);
                if (input is null) return;
                using var reader = new StreamReader(input, encoding, detectEncodingFromByteOrderMarks: true);
                var schema = new MemoryTable(table, false);
                var header = reader.ReadLine();
                if (!string.IsNullOrEmpty(header) && !schema.LoadTsv(header, new(encoding)))
                    report.Warn("variable-tsv-header", path, null, "The TSV header has an empty field name.");
                fields.AddRange(schema.Fields);
            }
            foreach (var f in fields)
            {
                var declaration = new VariableDeclaration(path, null, 1, "table", f.Type.ToString());
                if (declarations.GetValueOrDefault(new(VariableNameKind.Field, table, f.Name))?.Contains(declaration) != true)
                    Add(VariableNameKind.Field, table, f.Name, declaration);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        { report.Warn("variable-tsv-header", path, null, ex.Message); }
    }

    // The native expression compiler emits ____arg, ____N and ____d_N. Other underscore-prefixed names
    // occur in hand-written template declarations, including _tmp on its own; the prefix is not sufficient.
    private static bool CompilerRegister(string name) => name.StartsWith("____", StringComparison.Ordinal) &&
        (name == "____arg" || Digits(name.AsSpan(4)) || name.AsSpan(4).StartsWith("d_", StringComparison.Ordinal) && Digits(name.AsSpan(6)));
    private static bool Digits(ReadOnlySpan<char> s) => !s.IsEmpty && !s.ContainsAnyExceptInRange('0', '9');

    private static bool MenuTemporaries(List<LsbCommand> commands, int i)
    {
        // Two native LiveNovel menu expansions: three empty locals, the matching menu helper, then three
        // consecutive deletes. Suppress those declarations only, not the same names elsewhere in the game.
        if (i + 2 >= commands.Count || !Local(i, "_tmp", OperandType.String)) return false;
        bool textMenu = Local(i + 1, "_tmpno", OperandType.Integer) && Local(i + 2, "_tmpid", OperandType.String);
        if (!textMenu && !(Local(i + 1, "_tmp2", OperandType.String) && Local(i + 2, "_tmp3", OperandType.String))) return false;
        string helper = textMenu ? "選択メニュー/■選択実行" : "プレビューメニュー/■選択実行";
        bool called = false;
        for (int n = i + 3; n < commands.Count; n++)
        {
            var c = commands[n];
            if (c.Type == CommandType.Call)
            {
                string page = c.Get<LabelReference>("Page").Page.Text.Replace('\\', '/');
                called |= Path.ChangeExtension(page, null).EndsWith("/" + helper, StringComparison.OrdinalIgnoreCase);
            }
            if (c.Type is not (CommandType.VarNew or CommandType.VarDel) || c.Get<LsbString>("Name").Text != "_tmp") continue;
            return called && n + 2 < commands.Count && Enumerable.Range(0, 3).All(k => commands[n + k].Type == CommandType.VarDel &&
                commands[n + k].Get<LsbString>("Name").Text == commands[i + k].Get<LsbString>("Name").Text);
        }
        return false;

        bool Local(int at, string name, OperandType type) => commands[at] is { Type: CommandType.VarNew } c && c.Get<LsbString>("Name").Text == name &&
            c.Get<byte>("Scope") == (byte)VariableScope.Local && c.Get<byte>("Type") == (byte)type && c.Get<LiveParser>("InitVal").Operations.Count == 0;
    }

    internal VariableNameCatalog Build()
    {
        var metadata = new VariableNameMetadata { Entries = [] };
        foreach (var kind in Enum.GetValues<VariableNameKind>()) report.VariableNameKinds[kind.ToString().ToLowerInvariant()] = 0;
        foreach (var (k, sites) in declarations.OrderBy(d => d.Key.Kind).ThenBy(d => d.Key.Original, StringComparer.Ordinal).ThenBy(d => d.Key.Table, StringComparer.Ordinal))
        {
            metadata.Entries.Add(new(k.Kind, k.Table, k.Original, TranslationHash.Text(k.Original), sites));
            LocalizationReport.Count(report.VariableNameKinds, k.Kind.ToString().ToLowerInvariant());
        }
        return new(metadata, metadata.Entries.Select(a => new VnttEntry { Message = a.Original }).ToList(), report);
    }
}
