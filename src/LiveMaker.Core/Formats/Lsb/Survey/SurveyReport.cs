namespace LiveMaker.Core.Formats.Lsb.Survey;

public sealed record DistributionSummary(int Count, long Total, double Mean, int P90, int Maximum)
{
    internal static DistributionSummary From(List<int> values)
    {
        if (values.Count == 0) return new(0, 0, 0, 0, 0);
        values.Sort();
        var total = values.Sum(x => (long)x);
        return new(values.Count, total, (double)total / values.Count, values[(int)Math.Ceiling(values.Count * 0.9) - 1], values[^1]);
    }
}

public sealed class SurveyReport
{
    public int Files { get; internal set; }
    public long UncompressedBytes { get; internal set; }
    public SurveyArchiveInfo? Archive { get; internal set; }
    public Dictionary<string, long> FileTypes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> StorageMethods { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> MediaSignatures { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> AudioTypesByDirectory { get; } = new(StringComparer.Ordinal);
    public List<string> TextResourceFiles { get; } = [];
    public int Scripts { get; internal set; }
    public long ScriptBytes { get; internal set; }
    public Dictionary<string, long> ScriptVersions { get; } = new(StringComparer.Ordinal);
    public long Commands { get; internal set; }
    public Dictionary<string, long> CommandCounts { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> CompiledFunctions { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> SourceFunctions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> SourceFunctionsInVariables { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> SourceFunctionsInCalc { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int DynamicCalcCalls { get; internal set; }
    public List<string> ExpressionErrors { get; } = [];
    public int TextIns { get; internal set; }
    public int TextInsWithCharacters { get; internal set; }
    public int ScriptsWithText { get; internal set; }
    public int TextInsWithoutEventsVariablesImages { get; internal set; }
    public Dictionary<string, long> TpWordVersions { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> GlyphCounts { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> BreakCounts { get; } = new(StringComparer.Ordinal);
    public long VariableGlyphs => GlyphCounts.GetValueOrDefault("Variable") + GlyphCounts.GetValueOrDefault("HistChar");
    public DistributionSummary PageBreaksPerTextIns { get; internal set; } = new(0, 0, 0, 0, 0);
    public int AllPageSegments { get; internal set; }
    public int TextPageSegments { get; internal set; }
    public int PagesWithoutPlaceholders { get; internal set; }
    public int PagesWithNames { get; internal set; }
    public int PagesWithMultipleNames { get; internal set; }
    public int PagesWithMultipleDecorators { get; internal set; }
    public int PagesWithRuby { get; internal set; }
    public int RubyDecorators { get; internal set; }
    public DistributionSummary CharactersPerPage { get; internal set; } = new(0, 0, 0, 0, 0);
    public Dictionary<string, long> NameKeys { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> HistoryNameKeys { get; } = new(StringComparer.Ordinal);
    public int HistoryNameKeysWithBackslash => HistoryNameKeys.Keys.Count(k => k.Contains('\\', StringComparison.Ordinal));
    public long HistoryNameReferencesWithBackslash => HistoryNameKeys.Where(p => p.Key.Contains('\\', StringComparison.Ordinal)).Sum(p => p.Value);
    public Dictionary<string, long> NameCrossChecks { get; } = new(StringComparer.Ordinal);
    public string? NameTablePath { get; internal set; }
    public int NameTableRows { get; internal set; }
    public int NameImages { get; internal set; }
    public int NameTableRowsWithLiteralNewline { get; internal set; }
    public int FoundNameKeys { get; internal set; }
    public List<string> MissingNameKeys { get; } = [];
    public List<string> NameTableImagesMissing { get; } = [];
    public Dictionary<string, string> ResolvedNames { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> PrefixedEvents { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> UnprefixedEvents { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> EmptyBatchBoundaryTails { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<string>> CompiledEventHandlers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<string>> OfficialEventHandlers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> GraphicsSources { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> PagePrefixes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> FirstCharacterPrefixes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> BodyNonCharacters { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> BetweenCharactersNonCharacters { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> TextPropertyKinds { get; } = new(StringComparer.Ordinal);
}
