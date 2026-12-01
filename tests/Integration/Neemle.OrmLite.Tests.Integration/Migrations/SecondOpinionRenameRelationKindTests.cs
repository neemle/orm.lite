// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: RenameTable renames a view, materialized view, index or sequence on PostgreSQL as if it were a table (introduced, owner decision owed); ORML-387 owes the fix or the decision.
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SecondOpinionRenameRelationKindTests
{
    private const string Held = "HELD (section 803.8): ORML-387 owes the fix or the decision (ORML-287 FULL round 1).";

    // New: MAJOR, INTRODUCED.
    // src/Postgres/PostgresLowering.cs:227
    // src/Sql/StandardSerializer.Ddl.cs:191
    // PostgreSQL's ALTER TABLE rename machinery also accepts these relation
    // kinds. A typed table operation must not silently rename a different kind.
    // Smallest fix: check the resolved relation kind, while locking the same
    // object used by the rename. Keep actual tables, including partitions and
    // partitioned tables, supported.
    [SkippableTheory(Skip = Held)]
    [InlineData("CREATE VIEW target AS SELECT 1 AS id", "v")]
    [InlineData("CREATE MATERIALIZED VIEW target AS SELECT 1 AS id", "m")]
    [InlineData(
        "CREATE TABLE backing(id integer); CREATE INDEX target ON backing(id)", "i")]
    [InlineData("CREATE SEQUENCE target", "S")]
    public async Task RenameTable_refuses_a_relation_that_is_not_a_table(
        string setup, string expectedKind)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(setup);

        var oid = await scratch.ScalarAsync(
            "SELECT oid::text FROM pg_catalog.pg_class " +
            "WHERE oid = pg_catalog.to_regclass('public.target')");
        Assert.NotNull(oid);

        Assert.Equal(expectedKind, await scratch.ScalarAsync(
            "SELECT relkind::text FROM pg_catalog.pg_class WHERE oid = " + oid));

        var refusal = await Record.ExceptionAsync(() =>
            MigrationRunner.ApplyAsync(
                scratch.Db.DataSource, scratch.Db.Provider,
                [new RenameTable("target", "moved")]));

        // HEAD silently renames the view/materialized view/index/sequence.
        Assert.NotNull(refusal);
        Assert.Equal("target", await scratch.ScalarAsync(
            "SELECT relname FROM pg_catalog.pg_class WHERE oid = " + oid));
        Assert.Equal(expectedKind, await scratch.ScalarAsync(
            "SELECT relkind::text FROM pg_catalog.pg_class WHERE oid = " + oid));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_catalog.pg_class " +
            "WHERE oid = pg_catalog.to_regclass('public.moved')"));
    }
}
