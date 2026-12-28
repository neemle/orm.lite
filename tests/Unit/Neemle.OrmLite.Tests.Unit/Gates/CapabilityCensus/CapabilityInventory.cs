using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

internal static class CapabilityInventory
{
    public const string Header = "id\tkind\tname\tdocs\tchapters\tsurface\texception\tevidence";

    public const string None = "-";

    public static IReadOnlyList<InventoryRow> Parse(string text)
    {
        var lines = InventoryRule.Lines(text);
        InventoryRule.Require(
            lines.Count > 0 && lines[0] == Header, "G0: the inventory starts with the header line", Header);
        var rows = lines.Skip(1).Select(Row).ToArray();
        InventoryRule.Once(rows.Select(row => row.Id), "G1: an inventory id is used once");
        InventoryRule.Once(rows.SelectMany(Tokens), "G6: a surface token is used once");
        return rows;
    }

    public static IReadOnlyList<string> Unmatched(IEnumerable<string> names, IReadOnlyList<InventoryRow> rows)
    {
        var patterns = rows.SelectMany(Tokens).Select(Pattern).ToArray();
        var identities = names.ToArray();
        var families = identities.ToLookup(Family);
        return identities.Where(name => !patterns.Any(pattern => Covers(pattern, name, families)))
            .Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>The surface tokens that cover none of the names, by the matching rule of Unmatched.</summary>
    public static IReadOnlyList<string> Stale(IEnumerable<string> names, IReadOnlyList<InventoryRow> rows)
    {
        var identities = names.ToArray();
        var families = identities.ToLookup(Family);
        return rows.SelectMany(Tokens)
            .Where(token => !identities.Any(name => Covers(Pattern(token), name, families)))
            .Order(StringComparer.Ordinal).ToArray();
    }

    public static string Name(Type type) => type.FullName!;

    private static InventoryRow Row(string line)
    {
        var cells = line.Split('\t');
        InventoryRule.Require(
            cells.Length == 8 && cells.All(IsCell), "G0: a row is eight filled, trimmed, printable cells", line);
        var row = new InventoryRow
        {
            Id = cells[0],
            Kind = cells[1],
            Name = cells[2],
            Docs = cells[3],
            Chapters = cells[4],
            Surface = cells[5],
            Exception = cells[6],
            Evidence = cells[7],
        };
        InventoryCellGrammar.Check(row);
        InventoryKindGrammar.Check(row);
        return row;
    }

    private static bool IsCell(string cell) =>
        cell.Length > 0 && cell[0] != ' ' && cell[^1] != ' ' && !cell.Any(char.IsControl);

    private static string[] Tokens(InventoryRow row) => row.Surface == None ? [] : row.Surface.Split(' ');

    private static bool Covers(Regex pattern, string name, ILookup<string, string> families) =>
        pattern.IsMatch(name) || (families[Family(name)].Count() == 1 && pattern.IsMatch(Family(name)));

    private static string Family(string name) => Regex.Replace(name, "`[0-9]+", "");

    // A wildcard stands for name characters only, so a name outside the alphabet is reported.
    private static Regex Pattern(string token) =>
        InventoryRule.Exact(Regex.Escape(token).Replace("\\*", "[A-Za-z0-9_+`]*"));
}
