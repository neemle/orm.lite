using System;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// §803 provenance: ORML-115 FULL pass 2 round 1 (reviewer-authored; placed unchanged).
public sealed class CteRejectedPredicateTests
{
    [Fact]
    public void Rejected_predicate_does_not_reserve_a_table_name()
    {
        foreach (var db in new[] { Model.Pg(), Model.Lite() })
        {
            var query = Model.Branches(db);

            Assert.Throws<NotSupportedException>(() => query.Where(b =>
                Db.Exists<Leaf>(l => l.BranchId == b.Id)
                && b.Name.Trim() == "root"));

            Assert.Equal("SELECT * FROM \"branches\"", query.RenderSelect());

            var statement = db.Query(query.AsCte("leaves")).CompileSelect();

            Assert.Equal(
                "WITH \"leaves\" AS (SELECT * FROM \"branches\") " +
                "SELECT * FROM \"leaves\"",
                statement.Text);
            Assert.Empty(statement.Parameters);
        }
    }
}
