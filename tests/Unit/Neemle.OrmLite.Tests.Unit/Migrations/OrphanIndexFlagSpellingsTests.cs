using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-353 (D2, finding F11-A1): the orphan guard compares the stored text of an index with the text the library
// writes. A partial index over a flag is accepted in both spellings, the one written by an earlier version (the words
// true and false) and the one written now (1 and 0), and in no other.
public sealed class OrphanIndexFlagSpellingsTests
{
    private static EntityDescriptor Members(bool flag) =>
        EntityDescriptor.Of("Orphan.Member", "members", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Email", "email", ColumnType.Text, false, false)
            .Property("Active", "active", ColumnType.Bool, false, false)
            .Index("uq_members_email", true, false, "email")
            .Filter(IndexCondition.Of("active", IndexFilterOp.Equal, flag));

    private static Exception? Guard(bool flag, string literal)
    {
        var stored = "CREATE UNIQUE INDEX \"uq_members_email\" ON \"members\" (\"email\") "
            + "WHERE \"active\" = " + literal;
        var objects = new[] { new SqliteOrphanObject("index", "uq_members_email", "members", stored) };
        return Record.Exception(
            () => SqliteOrphanDefinitions.Indexes(SqliteProvider.Instance, Members(flag), objects));
    }

    [Theory(DisplayName = "a flag index is adopted in the declared flag spelling, old or current, and in no other")]
    [InlineData(true, "true", true)]
    [InlineData(true, "1", true)]
    [InlineData(false, "false", true)]
    [InlineData(false, "0", true)]
    [InlineData(true, "false", false)]
    [InlineData(true, "0", false)]
    [InlineData(false, "true", false)]
    [InlineData(false, "1", false)]
    public void Both_spellings_of_the_declared_flag_are_adopted(bool declared, string stored, bool adopted) =>
        Assert.Equal(adopted, Guard(declared, stored) is null);
}
