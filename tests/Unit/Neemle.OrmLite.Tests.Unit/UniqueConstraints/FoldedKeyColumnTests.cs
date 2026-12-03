// Origin (803 provenance): (ORML-286, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.UniqueConstraints;

// SQLite reads a and A as one column. The planner refuses that pair for UpdateData and InsertSelect (ORML-284, ORML-285);
// a key or unique constraint that names the same pair must be refused by the same rule, not left to the engines.
public sealed class FoldedKeyColumnTests
{
    [Fact(DisplayName = "a UNIQUE or PRIMARY KEY naming a and A is refused by the SQLite planner, as an UpdateData assigning a and A is")]
    public void Folded_duplicate_key_columns_are_refused()
    {
        var assigns = new UpdateData("t",
            [new Assignment(new ColumnRef("a"), new IntLit(1)), new Assignment(new ColumnRef("A"), new IntLit(2))], new BoolLit(true));

        var update = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([assigns]));
        Assert.Contains("SQLite reads as one column", update.Message, StringComparison.Ordinal);

        var unique = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate(
            [new AddConstraint("t", new UniqueDef("uq", [new ColumnRef("a"), new ColumnRef("A")]))]));
        Assert.Contains("SQLite reads as one column", unique.Message, StringComparison.Ordinal);

        var key = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate(
            [new CreateTable("t",
                [new ColumnDef("a", new TypeRef(ColumnType.Int32), Nullable: false), new ColumnDef("A", new TypeRef(ColumnType.Int32), Nullable: false)],
                [new TablePrimaryKey([new ColumnRef("a"), new ColumnRef("A")])])]));
        Assert.Contains("SQLite reads as one column", key.Message, StringComparison.Ordinal);

        DdlCompiler.Validate(assigns, PostgresProvider.Instance);
    }
}
