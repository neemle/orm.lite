using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>One admitted row of each kind, and one cell of it changed: what the grammar tests start from.</summary>
internal static class SampleInventory
{
    public const int Id = 0;
    public const int Kind = 1;
    public const int Name = 2;
    public const int Docs = 3;
    public const int Chapters = 4;
    public const int Surface = 5;
    public const int Exception = 6;
    public const int Evidence = 7;

    public const string Provider =
        "capability.row-lock\tprovider\tRowLock\tdocs/a.md#b\t17,17g\t-\t-\tsqlite=None postgres=Native";

    public const string Feature = "feature.sample\tfeature\tA sample\tdemo/README.md#b\t-\tExample.Sample\t-\t-";

    public const string ExceptionRow =
        "exception.packaging\texception\tPackaging\tdocs/a.md#b\t-\t-\tpackaging\ttests/A scripts/B.cs";

    public static string With(string row, int column, string value)
    {
        var cells = row.Split('\t');
        cells[column] = value;
        return string.Join('\t', cells);
    }

    public static string Text(params string[] rows) =>
        string.Join('\n', rows.Prepend(CapabilityInventory.Header)) + "\n";

    public static void Refused(string rule, string text)
    {
        var refusal = Assert.Throws<FormatException>(() => { _ = CapabilityInventory.Parse(text); });
        Assert.StartsWith(rule + ":", refusal.Message);
    }
}
