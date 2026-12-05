// Provenance (ORML-363, FULL, round 1): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// ORML-292 AC2 / ORML-363: the whole SQLSTATE class 23, except the five mapped states, stays the driver's.
public sealed class PostgresUnmappedConstraintStatesTests
{
    [Theory(DisplayName = "ORML-292 AC2 every other PostgreSQL 23xxx state is null, not just 23P01 and 23000")]
    [InlineData("23000")]
    [InlineData("23003")]
    [InlineData("23004")]
    [InlineData("23005")]
    [InlineData("23006")]
    [InlineData("23007")]
    [InlineData("23008")]
    [InlineData("23009")]
    [InlineData("23504")]
    [InlineData("23507")]
    [InlineData("23599")]
    [InlineData("23P01")]
    public void Every_other_23xxx_state_is_null(string state) =>
        Assert.Null(PostgresProvider.ConstraintKindOf(state));
}
