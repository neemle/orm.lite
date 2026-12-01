// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: the PostgreSQL rename guard names pg_trigger unqualified, so a shadowing relation hides the history triggers (introduced); ORML-387 owes the fix or the decision.
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SecondOpinionPostgresHistoryResolutionTests
{
    private const string Held = "HELD (section 803.8): ORML-387 owes the fix or the decision (ORML-287 FULL round 1).";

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
    [SkippableTheory(Skip = Held)]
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
}
