// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using System.Diagnostics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S5: a string member spelled in hexadecimal with very many digits must read in bounded time.
public sealed class AttackHexMemberCostTests
{
    [Fact(DisplayName = "ATTACK S5 a hexadecimal member of 100000 digits reads in bounded time")]
    public void A_hex_member_of_many_digits_reads_in_bounded_time()
    {
        var member = "0x" + new string('f', 100_000);
        var watch = Stopwatch.StartNew();
        var text = SqliteJsonInput.NumericText(member);
        watch.Stop();
        Assert.NotNull(text);
        Assert.True(watch.ElapsedMilliseconds < 250, $"one read took {watch.ElapsedMilliseconds} ms");
    }
}
