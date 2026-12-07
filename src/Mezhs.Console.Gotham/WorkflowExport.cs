using System.Text;

namespace Mezhs.Console.Gotham;

internal static class WorkflowExport
{
    internal static void Write(string path, string id, int offset, string heading, string details,
        IReadOnlyList<InstructionResult> results)
    {
        // A checkpoint is replaceable if the same advancement is retried before its state commits.
        var key = $"{Convert.ToHexString(Encoding.UTF8.GetBytes(id))}:{offset}";
        var start = $"<!-- gotham-export:{key} -->";
        var end = $"<!-- /gotham-export:{key} -->";
        var section = new StringBuilder();
        section.AppendLine(start).AppendLine($"### {Line(heading)}").AppendLine();
        section.AppendLine($"Execution: {Line(id)}");
        if (!string.IsNullOrWhiteSpace(details))
            section.AppendLine(details.TrimEnd());
        section.AppendLine();

        string? source = null;
        foreach (var entry in results)
        {
            if (source != entry.Source)
            {
                source = entry.Source;
                section.AppendLine().AppendLine($"#### {Line(source)}").AppendLine();
            }
            section.AppendLine($"- {Line(entry.Action)}: {Line(entry.Instruction)}");
            var result = string.IsNullOrWhiteSpace(entry.Result)
                ? Line(entry.Outcome) : $"{Line(entry.Outcome)} — {Line(entry.Result)}";
            section.AppendLine($"    - Result: {result}");
        }
        section.AppendLine().AppendLine(end);

        using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var reader = new StreamReader(file, Encoding.UTF8, true, 1024, leaveOpen: true);
        var existing = reader.ReadToEnd();
        var index = existing.IndexOf(start, StringComparison.Ordinal);
        string content;
        if (index >= 0)
        {
            var endIndex = existing.IndexOf(end, index + start.Length, StringComparison.Ordinal);
            if (endIndex < 0)
                throw new IOException("Incomplete workflow export checkpoint.");
            content = existing[..index] + section.ToString().TrimEnd() + existing[(endIndex + end.Length)..];
        }
        else
            content = (string.IsNullOrWhiteSpace(existing) ? "# Steps" : existing.TrimEnd())
                + Environment.NewLine + Environment.NewLine + section;

        file.Position = 0;
        file.SetLength(0);
        using var writer = new StreamWriter(file, new UTF8Encoding(false), 1024, leaveOpen: true);
        writer.Write(content);
    }

    private static string Line(string value) =>
        string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
