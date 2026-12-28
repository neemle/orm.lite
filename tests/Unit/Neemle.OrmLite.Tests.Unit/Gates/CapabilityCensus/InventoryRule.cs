using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>What the inventory and the gap list share: the line form (G0), and how a rule refuses.</summary>
internal static class InventoryRule
{
    public static IReadOnlyList<string> Lines(string text)
    {
        var unified = text.Replace("\r\n", "\n");
        Require(!unified.Contains('\r'), "G0: a CR belongs to a CRLF line end", "a lone CR");
        if (unified.Length == 0)
        {
            return [];
        }

        var lines = (unified[^1] == '\n' ? unified[..^1] : unified).Split('\n');
        Require(lines.All(line => line.Length > 0), "G0: a line is never empty", "an empty line");
        return lines;
    }

    public static Regex Exact(string pattern) => new("^(?:" + pattern + @")\z", RegexOptions.CultureInvariant);

    public static void Require(bool holds, string rule, string subject)
    {
        if (!holds)
        {
            throw new FormatException(rule + ": " + subject);
        }
    }

    public static void Once(IEnumerable<string> values, string rule)
    {
        var repeated = values.GroupBy(value => value, StringComparer.Ordinal).FirstOrDefault(all => all.Count() > 1);
        Require(repeated is null, rule, repeated?.Key ?? "");
    }
}
