using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287, what the three operations render. No engine: the statements are read, not run. The PostgreSQL rename is a
// guarded block and is pinned with the planner tests; here the statement of the standard serializer is.
public sealed class RenameAndSequenceRenderingTests
{
    private static IReadOnlyList<string> Postgres(Action<MigrationBuilder> build)
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);
        build(builder);
        return builder.Render(PostgresProvider.Instance);
    }

    [Fact(DisplayName = "SQLite renders RenameTable as the one plain ALTER TABLE statement")]
    public void Sqlite_renders_the_rename_plainly()
    {
        var builder = new MigrationBuilder(SqliteProvider.Instance).RenameTable("old_name", "new_name");

        Assert.Equal(["ALTER TABLE \"old_name\" RENAME TO \"new_name\""], builder.Render(SqliteProvider.Instance));
    }

    [Fact(DisplayName = "a table name with a quote or a space is quoted, not spliced")]
    public void Names_are_quoted()
    {
        var builder = new MigrationBuilder(SqliteProvider.Instance).RenameTable("it's \"a\"", "b c");

        Assert.Equal(["ALTER TABLE \"it's \"\"a\"\"\" RENAME TO \"b c\""], builder.Render(SqliteProvider.Instance));
    }

    [Theory(DisplayName = "CreateSequence renders its four flag combinations: IF NOT EXISTS only when asked, start and increment always")]
    [InlineData(true, "CREATE SEQUENCE IF NOT EXISTS \"s\" START WITH 10 INCREMENT BY 5")]
    [InlineData(false, "CREATE SEQUENCE \"s\" START WITH 10 INCREMENT BY 5")]
    public void CreateSequence_renders_the_guard(bool ifNotExists, string expected) =>
        Assert.Equal([expected], Postgres(b => b.CreateSequence("s", 10, 5, ifNotExists)));

    [Fact(DisplayName = "CreateSequence with the defaults starts at 1 and steps by 1")]
    public void CreateSequence_defaults() =>
        Assert.Equal(["CREATE SEQUENCE IF NOT EXISTS \"s\" START WITH 1 INCREMENT BY 1"], Postgres(b => b.CreateSequence("s")));

    [Theory(DisplayName = "CreateSequence writes start and increment as integer literals in that order, negative and extreme values included")]
    [InlineData(-1L, -1L, "START WITH -1 INCREMENT BY -1")]
    [InlineData(-5L, 3L, "START WITH -5 INCREMENT BY 3")]
    [InlineData(long.MinValue, long.MaxValue, "START WITH -9223372036854775808 INCREMENT BY 9223372036854775807")]
    [InlineData(long.MaxValue, long.MinValue, "START WITH 9223372036854775807 INCREMENT BY -9223372036854775808")]
    public void CreateSequence_literals(long start, long increment, string tail) =>
        Assert.Equal(["CREATE SEQUENCE \"s\" " + tail], Postgres(b => b.CreateSequence("s", start, increment, false)));

    [Theory(DisplayName = "DropSequence renders DROP SEQUENCE and IF EXISTS only when asked")]
    [InlineData(true, "DROP SEQUENCE IF EXISTS \"s\"")]
    [InlineData(false, "DROP SEQUENCE \"s\"")]
    public void DropSequence_renders_the_guard(bool ifExists, string expected) =>
        Assert.Equal([expected], Postgres(b => b.DropSequence("s", ifExists)));

    [Fact(DisplayName = "DropSequence guards by default")]
    public void DropSequence_defaults() =>
        Assert.Equal(["DROP SEQUENCE IF EXISTS \"s\""], Postgres(b => b.DropSequence("s")));

    [Fact(DisplayName = "an increment of zero is refused by the builder naming the parameter, and nothing is recorded")]
    public void A_zero_increment_is_refused_by_the_builder()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => builder.CreateSequence("s", 1, 0));

        Assert.Equal("increment", refusal.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "a hand-built node with an increment of zero still renders: the library does not copy the engine's refusal")]
    public void A_hand_built_zero_increment_renders()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).Add(new CreateSequence("s", 1, 0, false));

        Assert.Equal(["CREATE SEQUENCE \"s\" START WITH 1 INCREMENT BY 0"], builder.Render(PostgresProvider.Instance));
    }

    [Fact(DisplayName = "a sequence name is quoted, so a quote in it cannot end the identifier")]
    public void A_sequence_name_is_quoted() =>
        Assert.Equal(["DROP SEQUENCE \"a\"\"b\""], Postgres(b => b.DropSequence("a\"b", false)));
}
