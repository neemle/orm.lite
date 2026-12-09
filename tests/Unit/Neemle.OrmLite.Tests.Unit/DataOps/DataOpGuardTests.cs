using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 S1, the part that runs on doubles: SQLite plans both recorded data-op nodes as plain statements. The live
// parts (library-owned tables, row history, foreign key actions, the name limit and the SQLite fold on live Validate) are
// in the Integration tier's DataOpGuardTests.
public sealed class DataOpGuardTests
{
    [Fact(DisplayName = "ORML-284 S1 SQLite plans both recorded nodes as plain statements, so a migration of either op does not rebuild a table")]
    public void Sqlite_plans_both_nodes_as_statements()
    {
        var nodes = new MigrationBuilder(Neemle.OrmLite.Sqlite.SqliteProvider.Instance)
            .UpdateData("t", [ColumnAssignment.Set("a", ColumnValue.Integer(1))], ColumnPredicate.Always())
            .DeleteDataWhere("t", ColumnPredicate.Always()).Nodes;

        Assert.All(nodes, n => Assert.Equal(Neemle.OrmLite.Sqlite.Disposition.Statement, Neemle.OrmLite.Sqlite.SqliteDispositions.Of(n)));
    }
}
