namespace Neemle.OrmLite.Tests.Corpus;

public static partial class CorpusIndex
{
    internal enum DeviationKind
    {
        Changed,
        Removed,
        Added,
    }

    internal sealed record Deviation(string Case, DeviationKind Kind, string? OldText, string? NewText, string Reason);

    // One list item per deviation, word-wrapped at 120 characters: a deviation holds whole statements and a reason,
    // which a table row cannot wrap.
    internal static string Row(Deviation deviation) =>
        Wrap("- `" + deviation.Case + "`, " + deviation.Kind + ". Old text: " + Cell(deviation.OldText, "(none)")
            + ". New text: " + Cell(deviation.NewText, "(removed)") + ". Reason: " + Escape(deviation.Reason), 120)
        + "\n";

    // Breaks between words only; a continuation line is indented by two spaces, which keeps it inside the list item.
    // A single word longer than the width stays whole.
    internal static string Wrap(string text, int width)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Split(' '))
        {
            var joined = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && joined.Length > width)
            {
                lines.Add(current);
                current = "  " + word;
            }
            else
            {
                current = joined;
            }
        }
        lines.Add(current);
        return string.Join('\n', lines);
    }

    internal static string Escape(string text) =>
        text.Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r\n", "\\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

    private static string Cell(string? text, string absent) => text is null ? absent : "`" + Escape(text) + "`";
}
