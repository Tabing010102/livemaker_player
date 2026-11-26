using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;

namespace LiveMaker.Core.Localization;

/// <summary>Shared offline/runtime replacement. Validation is performed against the original model before any mutation.</summary>
public static class ScriptLocalization
{
    private sealed record Unit(TranslationAnchor Anchor, string Message, Func<string, Action?> Prepare,
        TpWord? Word = null, TextPageSegment? Page = null, PageTextCodec? Codec = null);

    /// <summary>Visible body of a validated VNTT page, for searching/display without control markers or Ruby readings.</summary>
    public static string VisiblePageText(string message)
    {
        var text = new StringBuilder(); bool ruby = false;
        foreach (var (plain, token) in PageTextCodec.Parse(message))
        {
            if (token is null) { if (!ruby) text.Append(plain); }
            else if (token.StartsWith("{{LV:Ruby:", StringComparison.Ordinal)) ruby = true;
            else if (token.StartsWith("{{LV:EndRuby:", StringComparison.Ordinal)) ruby = false;
        }
        return text.ToString();
    }

    public static TranslationCatalog Export(LsbScript script, string path, NameTable? names = null, LocalizationReport? report = null)
    {
        path = NormalizePath(path);
        report ??= new();
        report.Scripts++;
        var entries = new List<VnttEntry>();
        var metadata = new TranslationMetadata { Script = path };
        foreach (var unit in Units(script, path, report))
        {
            var resolved = new List<string>();
            var keys = new List<string>();
            if (unit.Page is { } page)
            {
                report.TextPages++;
                if (!page.NeedsPlaceholders) report.PagesWithoutPlaceholders++;
                if (unit.Word!.Glyphs.Skip(page.Body.Start).Take(page.Body.Length).OfType<CharacterGlyph>().Select(c => c.Decorator).Distinct().Take(2).Count() > 1)
                    report.PagesWithMultipleDecorators++;
                if (unit.Codec!.MarkedStyles) report.PagesWithStyleMarkers++;
                if (unit.Codec.HasRuby) report.PagesWithRuby++;
                foreach (var name in page.Names)
                {
                    keys.Add(name.Key);
                    LocalizationReport.Count(report.NameKeys, name.Key);
                    LocalizationReport.Count(report.NameCrossChecks, name.CrossCheck.ToString());
                    if (name.CrossCheck != NameCrossCheck.Match)
                        report.Warn("name-history", path, entries.Count, $"{name.Key}: {name.CrossCheck}; HistChar: {string.Join(", ", name.HistoryKeys)}");
                    var value = names is null ? NameTable.FallbackName(name.Key) : names.Resolve(name.Key);
                    if (string.IsNullOrEmpty(value)) report.Warn("name-missing", path, entries.Count, name.Key);
                    else
                    {
                        resolved.Add(value);
                        if (names is not null) LocalizationReport.Count(report.FoundNameKeys, name.Key);
                    }
                }
                // A partial multi-name list would destroy ordinal name alignment on import.
                if (resolved.Count != keys.Count) resolved.Clear();
                if (resolved.Count != 0) report.NamedPages++;
                if (resolved.Count > 1) report.MultipleNamePages++;
            }
            entries.Add(new VnttEntry
            {
                Name = resolved.Count == 1 ? resolved[0] : null,
                Names = resolved.Count > 1 ? resolved : null,
                Message = unit.Message
            });
            metadata.Entries.Add(unit.Anchor with { NameKeys = keys, OriginalNames = resolved });
        }
        return new(entries, metadata);
    }

    public static LocalizationReport Apply(LsbScript script, string path, TranslationCatalog catalog,
        NameTranslationMap? names = null, LocalizationReport? report = null)
    {
        path = NormalizePath(path);
        report ??= new();
        var metadata = catalog.Metadata;
        if (metadata.FormatVersion != 1 || !SamePath(metadata.Script, path))
        {
            report.Warn("catalog-header", path, null, "Unsupported metadata version or script path mismatch.");
            report.Rejected += catalog.Entries.Count;
            return report;
        }
        if (catalog.Entries.Count != metadata.Entries.Count)
        {
            report.Warn("entry-count", path, null, $"Translation count {catalog.Entries.Count} differs from anchor count {metadata.Entries.Count}; ordinal alignment is ambiguous.");
            report.Rejected += Math.Max(catalog.Entries.Count, metadata.Entries.Count);
            return report;
        }
        var indices = Enumerable.Range(0, catalog.Entries.Count);
        var deferred = script.Commands.Where(c => c.Fields.GetValueOrDefault("Text") is Lazy<TpWord>).ToDictionary(c => c.Index);
        if (deferred.Count != 0)
        {
            // Group *ordinal pairs* once. Validate the whole affected word before changing any of
            // its glyphs (including duplicate/stale anchors); normal properties still apply now.
            bool DeferredPage(int i) => metadata.Entries[i] is { Kind: "page" } a && deferred.ContainsKey(a.CommandIndex);
            var pages = indices.Where(DeferredPage).ToLookup(i => metadata.Entries[i].CommandIndex);
            foreach (var (index, command) in deferred)
            {
                var source = (Lazy<TpWord>)command.Fields["Text"];
                var ordinals = pages[index].ToArray();
                command.Fields["Text"] = new Lazy<TpWord>(() =>
                {
                    var word = source.Value;
                    ApplyUnits(script, path, catalog, names, report, PageUnits(word, path, index, command.LineNumber), ordinals);
                    return word;
                });
            }
            indices = indices.Where(i => !DeferredPage(i));
        }
        ApplyUnits(script, path, catalog, names, report, Units(script, path, null, skipDeferred: true), indices.ToArray());
        return report;
    }

    private static void ApplyUnits(LsbScript script, string path, TranslationCatalog catalog, NameTranslationMap? names,
        LocalizationReport report, IEnumerable<Unit> sourceUnits, int[] indices)
    {
        var metadata = catalog.Metadata;
        var units = sourceUnits.ToDictionary(u => Key(u.Anchor), StringComparer.Ordinal);
        if (units.Count != indices.Length)
            report.Warn("source-count", path, null, $"Source has {units.Count} units, catalog has {indices.Length}; validating individual anchors.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = indices.Select(i => metadata.Entries[i]).GroupBy(Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var pending = new List<(Unit Unit, Action Apply)>();
        foreach (int i in indices)
        {
            var anchor = metadata.Entries[i];
            var entry = catalog.Entries[i];
            var key = Key(anchor);
            try
            {
                if (!SamePath(anchor.Script, path) || !units.TryGetValue(key, out var unit) || duplicates.Contains(key) || !seen.Add(key))
                    throw new InvalidDataException("Anchor does not identify a unique source unit.");
                if (!string.Equals(anchor.OriginalHash, unit.Anchor.OriginalHash, StringComparison.Ordinal))
                    throw new InvalidDataException("Original hash mismatch.");
                if (!anchor.NameKeys.SequenceEqual(unit.Page?.Names.Select(n => n.Key) ?? [], StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException("Name-key anchor mismatch.");
                if (anchor.OriginalNames.Count != 0 && anchor.OriginalNames.Count != anchor.NameKeys.Count)
                    throw new InvalidDataException("Invalid original-name metadata.");
                var translatedNames = EntryNames(entry);
                if (translatedNames.Count != anchor.OriginalNames.Count) throw new InvalidDataException("Translated name count mismatch.");
                foreach (var name in translatedNames)
                    if (string.IsNullOrEmpty(name) || name.AsSpan().ContainsAny('\t', '\r', '\n')) throw new InvalidDataException("Names must be nonempty and contain no TSV delimiters.");
                if (entry.Message is null) throw new InvalidDataException("Missing message.");
                var action = unit.Prepare(entry.Message);
                if (action is not null) pending.Add((unit, action));
                for (var n = 0; n < translatedNames.Count; n++) names?.Add(anchor.OriginalNames[n], translatedNames[n]);
                report.Accepted++;
                if (action is not null || !translatedNames.SequenceEqual(anchor.OriginalNames, StringComparer.Ordinal)) report.Changed++;
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.EncoderFallbackException or ArgumentException)
            {
                report.Rejected++;
                report.Warn("entry-rejected", path, i, ex.Message);
            }
        }
        foreach (var item in pending.OrderByDescending(p => p.Unit.Anchor.CommandIndex).ThenByDescending(p => p.Unit.Anchor.PageIndex)) item.Apply();
        foreach (var word in pending.Select(p => p.Unit.Word).OfType<TpWord>().Distinct()) PageTextCodec.UpdateReferenceCounts(word);
        if (pending.Count != 0) script.Format = LsbFileFormat.Utf8;
    }

    internal static IReadOnlyList<string> EntryNames(VnttEntry entry)
    {
        if (entry.Name is not null && entry.Names is not null) throw new InvalidDataException("Use name or names, never both.");
        return entry.Name is { } name ? [name] : entry.Names ?? (IReadOnlyList<string>)[];
    }

    internal static string NormalizePath(string path) => GamePath.Normalize(path).Replace('\\', '/');
    internal static bool SamePath(string a, string b)
    {
        try { return string.Equals(NormalizePath(a), NormalizePath(b), StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
    }
    private static string Key(TranslationAnchor anchor) => FormattableString.Invariant($"{anchor.Kind}:{anchor.CommandIndex}:{anchor.LineNumber}:{anchor.PageIndex}:{anchor.Slot}");

    private static IEnumerable<Unit> PageUnits(TpWord word, string path, int commandIndex, uint line)
    {
        foreach (var page in TextPageSegmenter.Split(word).Where(p => p.ShouldExport))
        {
            var codec = new PageTextCodec(word, page);
            yield return new(new TranslationAnchor
            {
                Script = path, Kind = "page", CommandIndex = commandIndex, LineNumber = line,
                PageIndex = page.Index, OriginalHash = codec.Hash()
            }, codec.Message, codec.Prepare, word, page, codec);
        }
    }

    private static IEnumerable<Unit> Units(LsbScript script, string path, LocalizationReport? report, bool skipDeferred = false)
    {
        for (var commandIndex = 0; commandIndex < script.Commands.Count; commandIndex++)
        {
            var command = script.Commands[commandIndex];
            var word = command.Fields.GetValueOrDefault("Text") switch
            {
                Lazy<TpWord> when skipDeferred => null,
                DeferredWord raw => raw.ReadForScan(),
                _ => command.Text
            };
            if (word is not null)
                foreach (var unit in PageUnits(word, path, commandIndex, command.LineNumber)) yield return unit;
            foreach (var property in Properties(command))
            {
                if (report is not null) LocalizationReport.Count(report.PropertyKinds, property.Category + (property.Value is null ? " expression" : " constant"));
                if (property.Value is not { } value)
                {
                    report?.Warn("pr-text-expression", path, null, $"Command {commandIndex}, line {command.LineNumber}, {property.Slot}: {property.Expression}");
                    continue;
                }
                var single = new LsbScript { Version = script.Version, ParamType = script.ParamType, ParameterStreamSize = script.ParameterStreamSize };
                single.CommandParameterMasks.AddRange(script.CommandParameterMasks);
                single.Commands.Add(command);
                yield return new(new TranslationAnchor
                {
                    Script = path, Kind = "property", CommandIndex = commandIndex, LineNumber = command.LineNumber,
                    Slot = property.Slot, OriginalHash = TranslationHash.Bytes(single.Write(LsbFileFormat.Utf8))
                }, value, translated =>
                {
                    translated = VnttEntry.RestoreLineEndings(value, translated);
                    _ = LsbExtendedFormat.Utf8.GetByteCount(translated);
                    return value == translated ? null : () => property.Set(translated);
                });
            }
        }
    }

    private sealed record Property(string Slot, string Category, string? Value, Action<string> Set, string Expression);

    private static IEnumerable<Property> Properties(LsbCommand command)
    {
        for (var i = 0; i < command.Components.Count; i++)
        {
            var component = command.Components[i];
            if (component.Property != PropertyType.PR_TEXT) continue;
            yield return FromExpression(FormattableString.Invariant($"component:{i}:PR_TEXT"), "component", component.Expression);
        }
        if (command.Type == CommandType.SetProp && LiteralAssignments.Result(command.Get<LiveParser>("ObjProp")) is Operand.Integer { Value: (int)PropertyType.PR_TEXT })
            yield return FromExpression("SetProp:Value", "SetProp", command.Get<LiveParser>("Value"));
        var expressionIndex = 0;
        foreach (var expression in command.Expressions())
        {
            var literals = new LiteralAssignments();
            for (var i = 0; i < expression.Operations.Count; i++)
            {
                var operation = expression.Operations[i];
                if (operation.Operator == OperatorType.Function && operation.Function == CalcFunction.SetProp && operation.Operands.Count == 3
                    && literals.Resolve(operation.Operands[1]) is Operand.Integer { Value: (int)PropertyType.PR_TEXT })
                {
                    var value = (literals.Resolve(operation.Operands[2]) as Operand.String)?.Value.Text;
                    yield return new(FormattableString.Invariant($"expression:{expressionIndex}:operation:{i}:SetProp"), "function", value,
                        text => operation.Operands[2] = new Operand.String(LsbString.FromText(text, LsbExtendedFormat.Utf8)), expression.Render());
                }
                literals.Observe(operation);
            }
            expressionIndex++;
        }
    }

    private static Property FromExpression(string slot, string category, LiveParser expression) => new(slot, category,
        (LiteralAssignments.Result(expression) as Operand.String)?.Value.Text,
        text =>
        {
            // The native compiler commonly emits temp = "text"; result = temp. Keep the backing literal
            // in sync only for that private copy; never rewrite a shared or side-effecting definition.
            if (expression.Operations is [{ Operator: OperatorType.Assign, Operands: [Operand.String source] } first,
                    { Operator: OperatorType.Assign, Operands: [Operand.Variable temp] }]
                && first.Result.Text.StartsWith("____", StringComparison.Ordinal) && temp.Name.Text == first.Result.Text)
                source.Value.Text = text;
            expression.Operations[^1].Operands[0] = new Operand.String(LsbString.FromText(text, LsbExtendedFormat.Utf8));
        }, expression.Render());
}
