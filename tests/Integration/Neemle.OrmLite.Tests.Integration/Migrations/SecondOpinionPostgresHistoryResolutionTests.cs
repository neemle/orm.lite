using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SecondOpinionPostgresHistoryResolutionTests
{
    private static string Quote(string identifier) =>
        "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static Task ApplyAsync(Scratch scratch, params Node[] nodes) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, nodes);

    private static async Task InstallAsync(Scratch scratch)
    {
        await scratch.ExecuteAsync(
            "CREATE TABLE t(id uuid PRIMARY KEY, name text, deleted_at timestamptz)");
        await ApplyAsync(scratch, RowHistoryDdl.Install(
            [new RowHistoryTable("t", "id", "deleted_at", "", [])]));

        Assert.Equal("2", await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_catalog.pg_trigger " +
            "WHERE tgrelid = pg_catalog.to_regclass('public.t') " +
            "AND tgname IN ('row_history_u', 'row_history_d')"));
    }

    // L4 and search_path extension: MAJOR, INTRODUCED.
    // src/Postgres/PostgresLowering.cs:231
    // Smallest fix: qualify the system catalog as pg_catalog.pg_trigger.
    // Qualify catalog functions too, so an explicit search_path cannot replace them.
    [SkippableTheory]
    [InlineData(false, "t")]
    [InlineData(true, "t")]
    [InlineData(false, "MiX.ed%\"'\\$rn$")]
    public async Task A_shadow_catalog_cannot_hide_history(
        bool otherSchema, string table)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await InstallAsync(scratch);

        var oid = await scratch.ScalarAsync(
            "SELECT pg_catalog.to_regclass('public.t')::oid::text");
        Assert.NotNull(oid);

        if (table != "t")
            await scratch.ExecuteAsync("ALTER TABLE t RENAME TO " + Quote(table));

        var operations = new List<Node>();
        if (otherSchema)
        {
            operations.Add(new RawSql(null, "CREATE SCHEMA shadow"));
            operations.Add(new RawSql(
                null, "CREATE TABLE shadow.pg_trigger(tgrelid oid, tgname name)"));
            operations.Add(new RawSql(
                null, "SET LOCAL search_path = shadow, pg_catalog, public"));
        }
        else
        {
            operations.Add(new RawSql(
                null, "CREATE TEMP TABLE pg_trigger(tgrelid oid, tgname name)"));
        }

        operations.Add(new RenameTable(table, "moved"));

        var refusal = await Record.ExceptionAsync(() =>
            ApplyAsync(scratch, operations.ToArray()));

        // HEAD reads the empty shadow relation and completes the rename.
        Assert.NotNull(refusal);
        Assert.Contains(
            "history", refusal!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(table, await scratch.ScalarAsync(
            "SELECT relname FROM pg_catalog.pg_class WHERE oid = " + oid));
        Assert.Equal("2", await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_catalog.pg_trigger WHERE tgrelid = " + oid +
            " AND tgname IN ('row_history_u', 'row_history_d')"));
    }

    // New: MAJOR, INTRODUCED in the rename guard; the generic string escaper
    // itself is PRE-EXISTING.
    // src/Postgres/PostgresLowering.cs:233
    // src/Postgres/PostgresNames.cs:29
    // src/Sql/SqlWriter.cs:29
    // With standard_conforming_strings=off, '\b' changes the name passed to
    // to_regclass, while the double-quoted ALTER TABLE identifier is unchanged.
    // Smallest fix: emit PostgreSQL string literals with setting-independent
    // escaping, including the nested regclass identifier.
    [SkippableFact]
    public async Task Backslash_in_source_name_cannot_change_only_the_history_lookup()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await InstallAsync(scratch);

        const string table = "t\\b";
        var oid = await scratch.ScalarAsync(
            "SELECT pg_catalog.to_regclass('public.t')::oid::text");
        Assert.NotNull(oid);

        // The helper deliberately accepts only simple names. Raw rename preserves
        // the installed real triggers and gives this test its legal quoted name.
        await scratch.ExecuteAsync("ALTER TABLE t RENAME TO " + Quote(table));

        var refusal = await Record.ExceptionAsync(() => ApplyAsync(
            scratch,
            new RawSql(null, "SET LOCAL standard_conforming_strings = off"),
            new RenameTable(table, "moved")));

        Assert.NotNull(refusal);
        Assert.Contains(
            "history", refusal!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(table, await scratch.ScalarAsync(
            "SELECT relname FROM pg_catalog.pg_class WHERE oid = " + oid));
        Assert.Equal("2", await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_catalog.pg_trigger WHERE tgrelid = " + oid +
            " AND tgname IN ('row_history_u', 'row_history_d')"));
    }
}
