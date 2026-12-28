using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>X1 to X5: what the cells of a row owe each other by its kind.</summary>
internal static class InventoryKindGrammar
{
    private static readonly string[] Surfaceless =
        ["feature.pool-options", "feature.connection-urls", "feature.replica-reads"];

    private static readonly Regex Levels =
        InventoryRule.Exact("sqlite=(None|Emulated|Native) postgres=(None|Emulated|Native)");

    private static readonly Regex Evidence = InventoryRule.Exact("(tests|scripts)(/[A-Za-z0-9._-]+)+");

    public static void Check(InventoryRow row)
    {
        var exception = row.Kind == "exception";
        InventoryRule.Require(
            exception == (row.Exception != CapabilityInventory.None)
                && (!exception || row.Id == "exception." + row.Exception),
            "X1: an exception row, and only it, carries the key its id spells", row.Id);
        InventoryRule.Require(
            !exception || row.Chapters == CapabilityInventory.None, "X2: an exception row has no chapter", row.Id);
        switch (row.Kind)
        {
            case "provider":
                InventoryRule.Require(Levels.IsMatch(row.Evidence), "X3: evidence is the two levels", row.Id);
                break;
            case "feature":
                InventoryRule.Require(IsFeature(row), "X4: no evidence; a surface unless listed", row.Id);
                break;
            default:
                InventoryRule.Require(ArePaths(row.Evidence.Split(' ')), "X5: evidence is distinct paths", row.Id);
                break;
        }
    }

    private static bool IsFeature(InventoryRow row) => row.Evidence == CapabilityInventory.None
        && (row.Surface == CapabilityInventory.None) == Surfaceless.Contains(row.Id);

    private static bool ArePaths(string[] paths) => paths.All(IsPath) && paths.Distinct().Count() == paths.Length;

    // A "." segment is dropped before the test, so tests/./Tests does not pass for another folder.
    private static bool IsPath(string path) => Evidence.IsMatch(path) && !path.Contains("..")
        && path.Split('/').Where(segment => segment != ".").ToArray() is not ["tests", "Tests", ..];
}
