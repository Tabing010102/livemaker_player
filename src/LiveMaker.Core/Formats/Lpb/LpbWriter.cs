using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Formats.Lpb;

/// <summary>Writes native LPB settings, retaining original string bytes and unknown tail data.</summary>
public static class LpbWriter
{
    /// <summary>Build-time link check. Only init/exit are page fields; status strings and prompts are not.</summary>
    public static byte[] WriteLinked(this LpbProject project, IEnumerable<string> archiveNames, IReadOnlyList<LpbFolder>? folders = null)
    {
        var names = archiveNames.Select(GamePath.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Check(project.InitialScript.Text, "init_lsb", false);
        if (project.Version > 109) Check(project.ExitScript?.Text ?? "", "exit_lsb", true);
        return project.Write(folders);

        void Check(string page, string field, bool optional)
        {
            if (optional && page.Length == 0) return;
            if (!page.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase) || !names.Contains(GamePath.Normalize(page)))
                throw new InvalidDataException($"LPB {field} must reference an archived .lsb: {page}");
        }
    }

    public static byte[] Write(this LpbProject project, IReadOnlyList<LpbFolder>? folders = null)
    {
        LsbScript.ValidateVersion(project.Version);
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        writer.Write(project.Version); project.ProjectName.Write(writer);
        writer.Write(project.Width); writer.Write(project.Height);
        writer.Write(project.SecondaryWidth); writer.Write(project.SecondaryHeight);
        project.InitialScript.Write(writer);
        if (project.Version > 109) Required(project.ExitScript).Write(writer);
        project.ProjectDirectory.Write(writer); writer.Write(project.Unknown3); writer.Write(project.Flag1);
        if (project.Version >= 106) writer.Write(Required(project.Flag2));
        if (project.Version >= 109) Required(project.AudioFormats).Write(writer);
        if (project.Version >= 113) writer.Write(Required(project.Flag3));
        if (project.Version >= 114) writer.Write(Required(project.Flag4));
        if (project.Version >= 116) writer.Write(Required(project.Flag5));
        project.InsertDiskPrompt.Write(writer); project.ExitPrompt.Write(writer);
        writer.Write(project.SystemSettings.Count);
        foreach (var setting in project.SystemSettings)
        {
            if (setting.Value is Operand.Variable) throw new InvalidDataException("LPB settings cannot reference variables.");
            writer.Write((byte)setting.Value.Type); setting.Name.Write(writer);
            // The operand type precedes the name in LPB, unlike the normal operand encoding.
            using var value = new MemoryStream();
            using (var temporary = new BinaryWriter(value, System.Text.Encoding.UTF8, true)) setting.Value.Write(temporary);
            writer.Write(value.GetBuffer().AsSpan(1, checked((int)value.Length - 1)));
        }
        if (folders is null) writer.Write(project.UnparsedTail.Span);
        else
        {
            writer.Write(folders.Count);
            foreach (var folder in folders) { folder.Path.Write(writer); writer.Write(folder.Disk); }
        }
        return output.ToArray();
    }

    private static byte Required(byte? value) => value ?? throw new InvalidDataException("Missing version-required LPB flag.");
    private static LsbString Required(LsbString? value) => value ?? throw new InvalidDataException("Missing version-required LPB string.");
}
