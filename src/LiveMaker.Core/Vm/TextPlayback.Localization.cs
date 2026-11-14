using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class TextPlayback
{
    private readonly HashSet<int> localizedConsumedControls = [];

    /// <summary>Reflows a translated stream while retaining frozen variables, conditions and consumed events.</summary>
    internal void Relocalize(LmVm vm, SceneObject owner, TpWord replacement, IReadOnlyDictionary<string, string>? names = null)
    {
        if (Finished || DisplayOnly) return;
        var previous = prepared.ToArray();
        var cursor = GlyphIndex;
        var pageStart = pages[PageIndex].Start;
        var activeConditions = previous.Select(p => p.Glyph.Condition).ToHashSet();
        var controls = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
        for (int i = 0; i < Text.Glyphs.Count; i++)
        {
            if (!Stable(Text.Glyphs[i])) continue;
            var key = Key(Text.Glyphs[i], Text.Version);
            if (!controls.TryGetValue(key, out var queue)) controls.Add(key, queue = new());
            queue.Enqueue(i);
        }
        var map = new Dictionary<int, int>();
        for (int i = 0; i < replacement.Glyphs.Count; i++)
        {
            if (!Stable(replacement.Glyphs[i])) continue;
            if (controls.TryGetValue(Key(replacement.Glyphs[i], replacement.Version), out var queue) && queue.TryDequeue(out int source)) map.Add(i, source);
            else throw new InvalidDataException("Live translation changed a control glyph; reload requires the original control stream.");
        }
        if (controls.Values.Any(q => q.Count > 0)) throw new InvalidDataException("Live translation removed a control glyph.");
        var consumed = previous.Where(p => p.LayoutIndex < cursor && Control(p.Glyph)).Select(p => p.SourceIndex).Concat(localizedConsumedControls).ToHashSet();
        var bySource = previous.GroupBy(p => p.SourceIndex).ToDictionary(g => g.Key, g => g.ToArray());
        prepared.Clear(); localizedConsumedControls.Clear();
        Text = replacement;
        for (int i = 0; i < replacement.Glyphs.Count; i++)
        {
            var glyph = replacement.Glyphs[i];
            if (map.TryGetValue(i, out int source))
            {
                if (!bySource.TryGetValue(source, out var tokens)) continue;
                foreach (var token in tokens)
                {
                    var value = glyph is VariableGlyph { IsHistory: true } && token.Value is { } name && names?.TryGetValue(name, out var translated) == true ? translated : token.Value;
                    prepared.Add(new(i, glyph, value) { LayoutIndex = prepared.Count });
                }
                if (Control(glyph) && consumed.Contains(source)) localizedConsumedControls.Add(i);
            }
            else if (glyph.Condition < 0 || activeConditions.Contains(glyph.Condition))
                prepared.Add(new(i, glyph) { LayoutIndex = prepared.Count });
        }
        int newCursor = MapPosition(cursor), newPageStart = MapPosition(pageStart);
        BuildPages(vm, owner);
        PageIndex = Math.Max(0, pages.FindIndex(p => newPageStart >= p.Start && newPageStart < p.End));
        ClearVisible(); RestoreVisible(Math.Clamp(newCursor, pages[PageIndex].Start, pages[PageIndex].End));
        localizedConsumedControls.RemoveWhere(i => prepared.Any(p => p.SourceIndex == i && p.LayoutIndex < GlyphIndex));
        LayoutRevision++;

        int MapPosition(int position)
        {
            if (position == 0) return 0;
            if (position == previous.Length) return prepared.Count;
            var next = previous.FirstOrDefault(p => p.LayoutIndex >= position && Stable(p.Glyph));
            var last = previous.LastOrDefault(p => p.LayoutIndex < position && Stable(p.Glyph));
            int oldStart = last is null ? 0 : previous.Last(p => p.SourceIndex == last.SourceIndex).LayoutIndex + 1;
            int oldEnd = next?.LayoutIndex ?? previous.Length;
            float fraction = oldEnd == oldStart ? 0 : Math.Clamp((float)(position - oldStart) / (oldEnd - oldStart), 0, 1);
            int newStart = last is null ? 0 : prepared.LastOrDefault(p => map.GetValueOrDefault(p.SourceIndex, -1) == last.SourceIndex)?.LayoutIndex + 1 ?? 0;
            int newEnd = next is null ? prepared.Count : prepared.FirstOrDefault(p => map.GetValueOrDefault(p.SourceIndex, -1) == next.SourceIndex)?.LayoutIndex ?? prepared.Count;
            return newEnd < newStart ? newEnd : newStart + (int)MathF.Round((newEnd - newStart) * fraction);
        }
    }

    private static bool Stable(Glyph glyph) => glyph is not CharacterGlyph and not ReturnGlyph { Kind: TextBreak.Line };
    private static bool Control(Glyph glyph) => glyph is EventGlyph or ReturnGlyph { Kind: not TextBreak.Line };
    private static string Key(Glyph glyph, int version)
    {
        var word = new TpWord { Version = version }; word.Glyphs.Add(glyph);
        return Convert.ToBase64String(word.Write(unicodeCharacters: true));
    }
}
