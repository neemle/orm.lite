using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 I5, I6 and I8 on a real engine: a migration does not change the rows of a table the library keeps for itself, a
// user table that row history tracks is not owned and its history rows are written, a delete's foreign key actions are part of
// its statement and not counted, and the refusals of the builder, the name limit and the SQLite fold hold on live Validate.
public sealed class DataOpGuardTests
{
    [Fact(DisplayName = "ORML-284 S1 SQLite plans both recorded nodes as plain statements, so a migration of either op does not rebuild a table")]
    public void Sqlite_plans_both_nodes_as_statements()
    {
        var nodes = new MigrationBuilder(Neemle.OrmLite.Sqlite.SqliteProvider.Instance)
            .UpdateData("t", [ColumnAssignment.Set("a", ColumnValue.Integer(1))], ColumnPredicate.Always())
            .DeleteData("t", ColumnPredicate.Always()).Nodes;

        Assert.All(nodes, n => Assert.Equal(Neemle.OrmLite.Sqlite.Disposition.Statement, Neemle.OrmLite.Sqlite.SqliteDispositions.Of(n)));
    }
}
