using Neemle.OrmLite.Nodes;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-388 (F3 ADR, D2) on a real PostgreSQL: a guarded CreateSequence marks the sequence it creates with its
// migration's version, its derived Down drops only a sequence that carries that marker, and a relation of another
// kind is refused with the unit rolled back. The reviewer's cases (a sequence made outside the library, a table,
// index or view of the name) are the held SecondOpinionSequenceOwnershipTests; the cases here are the ones around
// them: who owns a sequence two migrations both guard, a strict create, a lost marker, a schema other than public, a
// quoted name, and a unit that fails after the create.
public sealed class SequenceOwnershipEngineTests
{
    private static Task<Scratch> OpenAsync() => Scratch.OpenAsync("postgres");

    private static MigrationContribution Migration(string version, params Node[] operations) =>
        MigrationContribution.Of(version, Reversibility.Reversible, operations);

    private static Task RunAsync(Scratch scratch, params MigrationContribution[] migrations) =>
        MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, migrations);

    private static Task RevertAsync(Scratch scratch, MigrationContribution migration) =>
        MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, migration);

    private static async Task<bool> ExistsAsync(Scratch scratch, string name) =>
        await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_catalog.pg_class WHERE relkind = 'S' AND relname = '" + name + "'") == "1";

    private static Task<string?> MarkerAsync(Scratch scratch, string qualified) => scratch.ScalarAsync(
        "SELECT pg_catalog.obj_description(pg_catalog.to_regclass('" + qualified + "'), 'pg_class')");

    private static Task<string?> RecordedAsync(Scratch scratch, string version) => scratch.ScalarAsync(
        "SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'");

    [SkippableFact(DisplayName = "PostgreSQL: a guarded create marks the sequence with the version of its "
        + "migration, and its Down drops it")]
    public async Task A_created_sequence_is_marked_and_dropped_by_its_own_down()
    {
        await using var scratch = await OpenAsync();
        var made = Migration("0100_seq", new CreateSequence("s", 10, 5));

        await RunAsync(scratch, made);

        Assert.Equal("ormlite:created:0100_seq", await MarkerAsync(scratch, "public.s"));
        Assert.Equal("10", await scratch.ScalarAsync("SELECT nextval('public.s')"));
        await RevertAsync(scratch, made);
        Assert.False(await ExistsAsync(scratch, "s"));
        Assert.Equal("0", await RecordedAsync(scratch, "0100_seq"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a sequence made by one migration and skipped by a second is kept by "
        + "the second's Down and dropped by the first's")]
    public async Task Two_migrations_guarding_one_sequence_each_undo_only_their_own()
    {
        await using var scratch = await OpenAsync();
        var first = Migration("0100_first", new CreateSequence("s"));
        var second = Migration("0200_second", new CreateSequence("s"));
        await RunAsync(scratch, first, second);
        var oid = await scratch.ScalarAsync("SELECT pg_catalog.to_regclass('public.s')::oid::text");

        await RevertAsync(scratch, second);

        Assert.Equal(oid, await scratch.ScalarAsync("SELECT pg_catalog.to_regclass('public.s')::oid::text"));
        Assert.Equal("ormlite:created:0100_first", await MarkerAsync(scratch, "public.s"));
        Assert.Equal("0", await RecordedAsync(scratch, "0200_second"));
        await RevertAsync(scratch, first);
        Assert.False(await ExistsAsync(scratch, "s"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a strict create carries no marker check, and its Down drops the "
        + "sequence it made")]
    public async Task A_strict_create_is_dropped_by_its_down()
    {
        await using var scratch = await OpenAsync();
        var strict = Migration("0100_strict", new CreateSequence("s", 1, 1, false));
        await RunAsync(scratch, strict);
        Assert.True(string.IsNullOrEmpty(await MarkerAsync(scratch, "public.s")));

        await RevertAsync(scratch, strict);

        Assert.False(await ExistsAsync(scratch, "s"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a sequence whose marker was replaced or never written is left by the "
        + "Down, with its position")]
    public async Task A_lost_or_missing_marker_leaves_the_sequence()
    {
        await using var scratch = await OpenAsync();
        var replaced = Migration("0100_replaced", new CreateSequence("a"));
        var legacy = Migration("0200_legacy", new CreateSequence("b"));
        await RunAsync(scratch, replaced, legacy);
        await scratch.ExecuteAsync("COMMENT ON SEQUENCE a IS 'the billing counter'");
        await scratch.ExecuteAsync("COMMENT ON SEQUENCE b IS NULL");
        Assert.Equal("1", await scratch.ScalarAsync("SELECT nextval('public.a')"));

        await RevertAsync(scratch, replaced);
        await RevertAsync(scratch, legacy);

        Assert.True(await ExistsAsync(scratch, "a"));
        Assert.True(await ExistsAsync(scratch, "b"));
        Assert.Equal("2", await scratch.ScalarAsync("SELECT nextval('public.a')"));
        Assert.Equal("the billing counter", await MarkerAsync(scratch, "public.a"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a name that needs quoting is created, marked and dropped")]
    public async Task A_quoted_name_round_trips()
    {
        await using var scratch = await OpenAsync();
        const string name = "Mixed \"Seq\"%$sq$";
        var made = Migration("0100_quoted", new CreateSequence(name));

        await RunAsync(scratch, made);

        var quoted = "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        Assert.Equal("ormlite:created:0100_quoted", await scratch.ScalarAsync(
            "SELECT pg_catalog.obj_description(pg_catalog.to_regclass('"
            + quoted.Replace("'", "''", StringComparison.Ordinal) + "'), 'pg_class')"));
        await RevertAsync(scratch, made);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM pg_catalog.pg_class WHERE relkind = 'S'"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: the guard reads the schema a create lands in, so a sequence of the "
        + "name in a later schema does not skip it")]
    public async Task The_creation_schema_decides_not_the_whole_search_path()
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync("CREATE SCHEMA other");
        await scratch.ExecuteAsync("CREATE SEQUENCE public.s START 100");
        var publicOid = await scratch.ScalarAsync("SELECT pg_catalog.to_regclass('public.s')::oid::text");

        await MigrationRunner.ApplyAsync(
            scratch.Db.DataSource, scratch.Db.Provider,
            [new RawSql(null, "SET LOCAL search_path = other, public"), new CreateSequence("s", 7, 1)]);

        Assert.Equal("ormlite:created:", await MarkerAsync(scratch, "other.s"));
        Assert.Equal("7", await scratch.ScalarAsync("SELECT nextval('other.s')"));
        Assert.Equal(publicOid, await scratch.ScalarAsync("SELECT pg_catalog.to_regclass('public.s')::oid::text"));
        Assert.Equal("100", await scratch.ScalarAsync("SELECT nextval('public.s')"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a unit that fails after the guarded create rolls the sequence back "
        + "and records nothing")]
    public async Task A_failing_unit_leaves_no_sequence()
    {
        await using var scratch = await OpenAsync();
        var failing = Migration("0100_fails", new CreateSequence("s"), new RawSql(null, "SELECT 1 / 0"));

        await Assert.ThrowsAsync<PostgresException>(() => RunAsync(scratch, failing));

        Assert.False(await ExistsAsync(scratch, "s"));
        Assert.Equal("0", await RecordedAsync(scratch, "0100_fails"));
    }

    [SkippableTheory(DisplayName = "PostgreSQL: the refusal of a relation that is not a sequence names the "
        + "relation and its kind, and the whole unit rolls back")]
    [InlineData("CREATE TABLE s(id integer)", "a table")]
    [InlineData("CREATE TABLE backing(id integer); CREATE INDEX s ON backing(id)", "an index")]
    [InlineData("CREATE VIEW s AS SELECT 1 AS id", "a view")]
    public async Task A_relation_of_another_kind_is_refused_by_name_and_kind(string setup, string kind)
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync(setup);
        var made = new CreateTable("made", NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Int64))]));
        var refused = Migration("0100_refused", made, new CreateSequence("s"));

        var error = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(scratch, refused));

        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        var expected = "cannot create sequence s: a relation of that name already exists and it is " + kind + ",";
        Assert.Contains(expected, error.MessageText, StringComparison.Ordinal);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM pg_catalog.pg_class WHERE relname = 'made'"));
        Assert.Equal("0", await RecordedAsync(scratch, "0100_refused"));
    }
}
