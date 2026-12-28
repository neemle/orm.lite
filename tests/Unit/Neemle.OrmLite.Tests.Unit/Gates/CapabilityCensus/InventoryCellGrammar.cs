using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>G1 to G7: what one cell of a row may hold. Repeats across rows are refused by the parser.</summary>
internal static class InventoryCellGrammar
{
    private static readonly Regex Id =
        InventoryRule.Exact(@"(capability|feature|exception)\.[a-z0-9]+(-[a-z0-9]+)*");

    private static readonly Regex ProviderName = InventoryRule.Exact("[A-Z][A-Za-z0-9]*");

    private static readonly Regex Docs =
        InventoryRule.Exact(@"(docs/[A-Za-z0-9._/-]+|demo/README)\.md#[a-z0-9_-]+");

    private static readonly Regex Chapter = InventoryRule.Exact("[1-9][0-9]*[a-z]{0,2}");

    private static readonly Regex Token =
        InventoryRule.Exact(@"([A-Za-z0-9_+]+\.)+[A-Za-z0-9_+]+(\*|`[0-9]+)?");

    private static readonly Regex Key = InventoryRule.Exact("[a-z0-9]+(-[a-z0-9]+)*");

    public static void Check(InventoryRow row)
    {
        var prefix = Prefix(row);
        InventoryRule.Require(Id.IsMatch(row.Id), "G1: an id is a prefix and a kebab name", row.Id);
        InventoryRule.Require(
            row.Id.StartsWith(prefix, StringComparison.Ordinal), "G2: the id prefix follows the kind", row.Id);
        InventoryRule.Require(IsName(row), "G3: a provider is named by the value its id spells", row.Id);
        InventoryRule.Require(IsDocs(row.Docs), "G4: docs is a documentation page and an anchor", row.Id);
        InventoryRule.Require(
            row.Chapters == CapabilityInventory.None || IsChapters(row.Chapters.Split(',')),
            "G5: chapters are distinct printed ids joined by commas", row.Id);
        InventoryRule.Require(
            row.Surface == CapabilityInventory.None || row.Surface.Split(' ').All(Token.IsMatch),
            "G6: a surface token is a dotted name with one wildcard or an arity at its end", row.Id);
        InventoryRule.Require(
            row.Exception == CapabilityInventory.None || Key.IsMatch(row.Exception),
            "G7: an exception key is a kebab name", row.Id);
    }

    private static string Prefix(InventoryRow row) => row.Kind switch
    {
        "provider" => "capability.",
        "feature" => "feature.",
        "exception" => "exception.",
        _ => throw new FormatException("G2: a kind is provider, feature or exception: " + row.Id),
    };

    private static bool IsName(InventoryRow row) => row.Kind == "provider"
        ? ProviderName.IsMatch(row.Name) && row.Id == "capability." + Kebab(row.Name)
        : row.Name != CapabilityInventory.None;

    private static string Kebab(string name) => Regex.Replace(name, "(?<!^)(?=[A-Z])", "-").ToLowerInvariant();

    private static bool IsDocs(string docs) => Docs.IsMatch(docs) && !docs.Split('#')[0].Split('/').Contains("..");

    private static bool IsChapters(string[] ids) => ids.All(Chapter.IsMatch) && ids.Distinct().Count() == ids.Length;
}
