using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287, the identifier limit (AC1, AC2): the name a rename or a create declares is checked against what the
// provider keeps; the name it leaves behind or drops is not. PostgreSQL keeps 63 bytes, SQLite states no limit.
public sealed class RenameAndSequenceIdentifierTests
{
    private static readonly string Long = new('n', 64);

    private static readonly string Fits = new('n', 63);

    private static void Render(ISqlProvider provider, Action<MigrationBuilder> build)
    {
        var builder = new MigrationBuilder(provider);
        build(builder);
        builder.Render(provider);
    }

    [Fact(DisplayName = "a rename to a name of 64 bytes is refused as a table name on PostgreSQL, and one of 63 is not")]
    public void The_new_table_name_is_checked()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(() => Render(PostgresProvider.Instance, b => b.RenameTable("old", Long)));

        Assert.Equal("table", refusal.Kind);
        Assert.Equal(Long, refusal.Name);
        Assert.Equal(63, refusal.Limit);
        Render(PostgresProvider.Instance, b => b.RenameTable("old", Fits));
    }

    [Fact(DisplayName = "the old name of a rename is not checked: a server that cut it once cuts it the same way again")]
    public void The_old_table_name_is_not_checked() =>
        Render(PostgresProvider.Instance, b => b.RenameTable(Long, "new"));

    [Fact(DisplayName = "a sequence of 64 bytes is refused as a sequence name on PostgreSQL, and one of 63 is not")]
    public void The_sequence_name_is_checked()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(() => Render(PostgresProvider.Instance, b => b.CreateSequence(Long)));

        Assert.Equal("sequence", refusal.Kind);
        Assert.Equal(Long, refusal.Name);
        Render(PostgresProvider.Instance, b => b.CreateSequence(Fits));
    }

    [Fact(DisplayName = "dropping a sequence whose name is long is not checked")]
    public void A_long_drop_is_not_checked() =>
        Render(PostgresProvider.Instance, b => b.DropSequence(Long));

    [Fact(DisplayName = "SQLite states no limit, so a long new table name renders")]
    public void Sqlite_states_no_limit() =>
        Render(SqliteProvider.Instance, b => b.RenameTable("old", Long));
}
