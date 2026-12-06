// Provenance (ORML-353, section 803 FULL, round 1, finding F11-A1): reviewer-authored, placed with its comments
// wrapped and this header added. The first test failed on the head that carried ORML-353 D2 before the orphan guard
// asked for the earlier spelling of a flag; the second is a pin that passed before the fix and keeps the guard closed.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-353 (D2) upgrade path: the orphan guard adopts a table the library did not create only when every dependent
// object carries exactly the text the library writes. A partial index over a flag was written by an earlier version
// with the bare word true; the serializer now writes 1, so the guard refuses the library's own earlier output.
public sealed class OrphanIndexFlagTextTests
{
    private static EntityDescriptor Members() =>
        EntityDescriptor.Of("Orphan.Member", "members", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Email", "email", ColumnType.Text, false, false)
            .Property("Active", "active", ColumnType.Bool, false, false)
            .Index("uq_members_email", true, false, "email")
            .Filter(IndexCondition.Of("active", IndexFilterOp.Equal, true));

    [Fact(DisplayName = "the orphan guard adopts a flag index whose stored text has the flag word of an older version")]
    public void A_stored_flag_index_written_with_the_old_word_is_still_adopted()
    {
        // What SQLite kept before ORML-353 (D2): its own head, then the rendered text from the index name on.
        const string Stored =
            "CREATE UNIQUE INDEX \"uq_members_email\" ON \"members\" (\"email\") WHERE \"active\" = true";
        var objects = new[] { new SqliteOrphanObject("index", "uq_members_email", "members", Stored) };

        var error = Record.Exception(
            () => SqliteOrphanDefinitions.Indexes(SqliteProvider.Instance, Members(), objects));

        Assert.Null(error);
    }

    // Pin for the fix, not a failing test: it passes before the fix and must keep passing, so the tolerant compare
    // does not open the guard. It kills the mutation that deletes the Any(...) predicate of the guard.
    [Fact(DisplayName = "an index that is not the declared one is still refused")]
    public void A_different_index_is_still_refused()
    {
        const string Stored =
            "CREATE UNIQUE INDEX \"uq_members_email\" ON \"members\" (\"email\") WHERE \"active\" = false";
        var objects = new[] { new SqliteOrphanObject("index", "uq_members_email", "members", Stored) };

        Assert.NotNull(Record.Exception(
            () => SqliteOrphanDefinitions.Indexes(SqliteProvider.Instance, Members(), objects)));
    }
}
