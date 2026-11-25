using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Localization;

/// <summary>Text-track segment catalogs and in-memory replacement; binary media stays in its native format.</summary>
public static class CinemaLocalization
{
    public static TranslationCatalog Export(CinemaDocument cinema, string path, LocalizationReport? report = null)
    {
        path = ScriptLocalization.NormalizePath(path);
        var metadata = new TranslationMetadata { Script = path };
        var entries = new List<VnttEntry>();
        for (var i = 0; i < cinema.Tracks.Count; i++)
        {
            var track = cinema.Tracks[i];
            if (track.Content is not CinemaText text) continue;
            entries.Add(new() { Message = text.Text });
            metadata.Entries.Add(new()
            {
                Script = path, Kind = "cinema", PageIndex = i, Slot = "text",
                OriginalHash = TranslationHash.Text(TranslationHash.Bytes(cinema.OriginalBytes.Span.Slice(track.Offset, track.ByteLength)) + "\n" + text.Text)
            });
            if (report is not null) report.CinemaSegments++;
        }
        return new(entries, metadata);
    }

    public static LocalizationReport Apply(CinemaDocument cinema, string path, TranslationCatalog catalog, LocalizationReport? report = null)
    {
        report ??= new();
        var source = Export(cinema, path);
        if (catalog.Metadata.FormatVersion != 1 || !ScriptLocalization.SamePath(catalog.Metadata.Script, path)
            || catalog.Entries.Count != catalog.Metadata.Entries.Count)
        {
            report.Warn("cinema-catalog", path, null, "Invalid cinema catalog header or entry count.");
            report.Rejected += Math.Max(catalog.Entries.Count, catalog.Metadata.Entries.Count);
            return report;
        }
        var anchors = source.Metadata.Entries.ToDictionary(a => a.PageIndex);
        var duplicates = catalog.Metadata.Entries.GroupBy(a => a.PageIndex).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        for (var i = 0; i < catalog.Entries.Count; i++)
        {
            var anchor = catalog.Metadata.Entries[i];
            try
            {
                if (!ScriptLocalization.SamePath(anchor.Script, path) || anchor.Kind != "cinema" || anchor.Slot != "text"
                    || anchor.CommandIndex != -1 || anchor.LineNumber != 0 || anchor.NameKeys.Count != 0 || anchor.OriginalNames.Count != 0
                    || !anchors.TryGetValue(anchor.PageIndex, out var original) || duplicates.Contains(anchor.PageIndex)
                    || original.OriginalHash != anchor.OriginalHash) throw new InvalidDataException("Cinema anchor/hash mismatch.");
                var entry = catalog.Entries[i];
                if (entry.Message is null || ScriptLocalization.EntryNames(entry).Count != 0) throw new InvalidDataException("Cinema entries contain only message.");
                _ = LsbExtendedFormat.Utf8.GetByteCount(entry.Message);
                var track = cinema.Tracks[anchor.PageIndex];
                var text = (CinemaText)track.Content;
                var translated = VnttEntry.RestoreLineEndings(text.Text, entry.Message);
                if (text.Text != translated)
                {
                    track.Content = text with { Text = translated };
                    report.Changed++;
                }
                report.Accepted++;
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                report.Rejected++;
                report.Warn("entry-rejected", path, i, ex.Message);
            }
        }
        return report;
    }
}
