// Provenance (ORML-141, FULL, round 1): reviewer-authored test source, placed unchanged except this header. It FAILS at
// the head of the chain (7604eea) for the stated reason; DEV fixes the implementation and the test must then pass unedited
// (section 803.8: never deleted, never weakened).
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class AttackExclusiveDocumentationTests
{
    [Fact]
    public void Documentation_does_not_promise_a_barrier_at_method_entry()
    {
        var file = Path.Combine(
            Maintenance.Repository.Root, "docs", "maintenance.md");
        var text = Regex.Replace(File.ReadAllText(file), @"\s+", " ");

        Assert.DoesNotContain(
            "from the moment it starts every caller that comes after it waits too",
            text,
            StringComparison.Ordinal);
    }
}
