using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.SqliteRules;

// ORML-386 (ADR a4b0ba86 v3, D-S): the footprint of a Script member is declared for EVERY node of the roster, so a node
// added to the roster without a footprint fails here and not in a user's migration. A node of a type the table does not
// know is refused (fail closed), and the table is pinned for the operations that change what another reads.
public sealed class SqliteFootprintRosterTests
{
    private sealed record Unclassified : Leaf
    {
        public override void Accept(INodeVisitor visitor) => throw new NotSupportedException();
    }

    [Fact(DisplayName = "every node of the roster has a footprint on SQLite")]
    public void Every_roster_node_has_a_footprint()
    {
        foreach (var node in DdlNodeRoster.Samples) Assert.Null(Record.Exception(() => SqliteFootprints.Of(node)));
    }

    [Fact(DisplayName = "a node of a type no arm knows is refused by name and not treated as inert")]
    public void An_unknown_node_is_refused()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => SqliteFootprints.Of(new Unclassified()));

        Assert.Contains(nameof(Unclassified), refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the statements that only write and the nodes that plan nothing from the catalogue read nothing")]
    public void Static_nodes_read_nothing()
    {
        foreach (var node in DdlNodeRoster.Samples.Where(n => n is CreateTable or CreateView or InsertData or DeleteData
            or UpdateData or DeleteDataWhere or InsertSelect or RawSql or Script or RowHistoryFunction))
            Assert.Equal(SqliteState.None, SqliteFootprints.Of(node).Reads);
    }

    [Fact(DisplayName = "an index with a lowered or collated term reads the column types, a plain one reads nothing")]
    public void A_lowered_index_term_reads_the_shape()
    {
        var plain = new CreateIndex("i", "t", [new ColumnRef("c")]);
        var lowered = new CreateIndex("i", "t", [new Call(Fn.Lower, [new ColumnRef("c")])]);
        var collated = new CreateIndex("i", "t", [new OrderTerm(new ColumnRef("c"), false, NullsPlacement.Unspecified, "NOCASE")]);

        Assert.Equal(SqliteState.None, SqliteFootprints.Of(plain).Reads);
        Assert.Equal(SqliteState.Shape, SqliteFootprints.Of(lowered).Reads);
        Assert.Equal(SqliteState.Shape, SqliteFootprints.Of(collated).Reads);
    }

    [Fact(DisplayName = "a column that SQLite adds natively reads the shape and the history, one that needs a rebuild also "
        + "reads the indexes and triggers")]
    public void A_rebuilding_column_reads_the_objects_too()
    {
        var native = new AddColumn("t", new ColumnDef("c", new TypeRef(ColumnType.Text)));
        var rebuilt = new AddColumn("t", new ColumnDef("c", new TypeRef(ColumnType.Text), false));

        Assert.Equal(SqliteState.Shape | SqliteState.History, SqliteFootprints.Of(native).Reads);
        Assert.Equal(SqliteState.Shape | SqliteState.Objects | SqliteState.History, SqliteFootprints.Of(rebuilt).Reads);
    }
}
