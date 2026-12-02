// Provenance (section 803.8): ORML-280, FULL, round 2. Reviewer-authored source, placed unchanged except for this header line.
using System.Runtime.CompilerServices;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class IndexFilterDuplicateSizeAttackTests
{
    private const string Refusal = "an index condition compares with text, a number or a flag.";

    private static string SelfPath([CallerFilePath] string path = "") => path;

    [Fact(DisplayName = "ATTACK-6 the index condition's value refusal is written once, not once per mapping of a value", Skip = "HELD (section 803.8): ORML-524 owes one value mapping in IndexCondition (ORML-280 FULL round 2, finding R3-07, attempt A6)")]
    public void Refusal_for_a_value_is_written_once()
    {
        var directory = Path.GetDirectoryName(SelfPath())!;
        var source = Path.GetFullPath(Path.Combine(directory, "..", "..", "..", "..", "src", "Runtime", "IndexFilter.cs"));

        var hits = File.ReadAllLines(source).Count(line => line.Contains(Refusal, StringComparison.Ordinal));

        Assert.Equal(1, hits);
    }
}
