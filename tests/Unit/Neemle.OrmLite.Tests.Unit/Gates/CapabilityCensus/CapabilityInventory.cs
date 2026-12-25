using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

internal sealed record InventoryRow(
    string Id, string Kind, string Name, string Docs, string Chapters, string Surface, string Exception, string Evidence);

internal static class CapabilityInventory
{
    public const string Header = "id\tkind\tname\tdocs\tchapters\tsurface\texception\tevidence";

    public const string None = "-";

    public static IReadOnlyList<InventoryRow> Parse(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
        return lines.Length > 0 && lines[0] == Header
            ? lines.Skip(1).Select(Row).ToArray()
            : throw new FormatException("the inventory starts with the header line " + Header);
    }

    public static IReadOnlyList<string> Unmatched(IEnumerable<Type> types, IReadOnlyList<InventoryRow> rows)
    {
        var patterns = rows.Where(row => row.Surface != None)
            .SelectMany(row => row.Surface.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(IsNarrow).Select(Pattern).ToArray();
        return types.Select(Name).Where(name => !patterns.Any(pattern => pattern.IsMatch(name)))
            .Order(StringComparer.Ordinal).ToArray();
    }

    private static InventoryRow Row(string line)
    {
        var cells = line.Split('\t');
        return cells.Length == 8 && cells.All(cell => cell.Length > 0)
            ? new InventoryRow(cells[0], cells[1], cells[2], cells[3], cells[4], cells[5], cells[6], cells[7])
            : throw new FormatException("an inventory row has eight filled columns: " + line);
    }

    private static bool IsNarrow(string glob) => glob[(glob.LastIndexOf('.') + 1)..] != "*";

    private static Regex Pattern(string glob) =>
        new("^" + Regex.Escape(glob).Replace("\\*", "[^.]*") + "$", RegexOptions.CultureInvariant);

    private static string Name(Type type) => Regex.Replace(type.FullName!, "`[0-9]+", "");
}
