using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

internal static class CapabilityInventory
{
    public const string Header = "id\tkind\tname\tdocs\tchapters\tsurface\texception\tevidence";

    public const string None = "-";

    private static readonly string[] Kinds = ["provider", "feature", "exception"];

    private static readonly Regex WellFormed =
        new(@"^([\w`+]+\.)*([\w`+]+\*?|\*)$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<InventoryRow> Parse(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))
            .ToArray();
        var rows = lines.Length > 0 && lines[0] == Header
            ? lines.Skip(1).Select(Row).ToArray()
            : throw new FormatException("the inventory starts with the header line " + Header);
        var repeated = rows.GroupBy(row => row.Id).FirstOrDefault(group => group.Count() > 1);
        return repeated is null
            ? rows
            : throw new FormatException("an inventory id is used once: " + repeated.Key);
    }

    public static IReadOnlyList<string> Unmatched(IEnumerable<string> names, IReadOnlyList<InventoryRow> rows)
    {
        var patterns = rows.Where(row => row.Surface != None)
            .SelectMany(row => Globs(row.Surface))
            .Where(IsNarrow).Select(Pattern).ToArray();
        var identities = names.ToArray();
        var families = identities.ToLookup(Family);
        return identities.Where(name => !patterns.Any(pattern => Covers(pattern, name, families)))
            .Order(StringComparer.Ordinal).ToArray();
    }

    public static string Name(Type type) => type.FullName!;

    private static InventoryRow Row(string line)
    {
        var cells = line.Split('\t');
        if (cells.Length != 8 || cells.Any(cell => cell.Length == 0))
        {
            throw new FormatException("an inventory row has eight filled columns: " + line);
        }

        if (!Kinds.Contains(cells[1]))
        {
            throw new FormatException("an inventory kind is provider, feature or exception: " + line);
        }

        return cells[5] == None || Globs(cells[5]).All(glob => WellFormed.IsMatch(glob))
            ? new InventoryRow
            {
                Id = cells[0],
                Kind = cells[1],
                Name = cells[2],
                Chapters = cells[4],
                Surface = cells[5],
                Exception = cells[6],
                Evidence = cells[7],
            }
            : throw new FormatException("a surface takes one wildcard, at the end of a name: " + line);
    }

    private static string[] Globs(string surface) => surface.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static bool Covers(Regex pattern, string name, ILookup<string, string> families) =>
        pattern.IsMatch(name) || (families[Family(name)].Count() == 1 && pattern.IsMatch(Family(name)));

    private static string Family(string name) => Regex.Replace(name, "`[0-9]+", "");

    private static bool IsNarrow(string glob) => glob[(glob.LastIndexOf('.') + 1)..] != "*";

    private static Regex Pattern(string glob) =>
        new("^" + Regex.Escape(glob).Replace("\\*", "[^.]*") + "$", RegexOptions.CultureInvariant);
}
