// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: the derived Down of CreateSequence drops a sequence the migration did not create, and IF NOT EXISTS is satisfied by a table, index or view (introduced, documented design); ORML-388 owes the fix or the decision.
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SecondOpinionSequenceOwnershipTests
{
    private const string Held = "HELD (section 803.8): ORML-388 owes the fix or the decision (ORML-287 FULL round 1).";

    // L5: MAJOR, INTRODUCED for sequences.
    // src/Runtime/MigrationOps.cs:30
    // Unconditional inverses for other guarded creates existed in the parent.
    // Smallest fix preserving IF NOT EXISTS semantics: record whether this
    // migration created the sequence, and let Down drop only that owned object.
    //
    // Boundary options here exercise the skipped-create path. They do not claim
    // that these options are all valid for a newly created sequence.
    [SkippableTheory(Skip = Held)]
    [InlineData(1L, 1L)]
    [InlineData(long.MaxValue, long.MaxValue)]
    [InlineData(long.MinValue, long.MinValue)]
    [InlineData(long.MinValue, long.MaxValue)]
    [InlineData(long.MaxValue, long.MinValue)]
    [InlineData(0L, 1L)]
    [InlineData(-1L, 1L)]
    [InlineData(1L, -1L)]
    [InlineData(1L, 0L)]
    public async Task Derived_down_preserves_a_sequence_the_migration_did_not_create(
        long start, long increment)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync("CREATE SEQUENCE s START 100");

        var oid = await scratch.ScalarAsync(
            "SELECT oid::text FROM pg_catalog.pg_class " +
            "WHERE oid = pg_catalog.to_regclass('public.s') AND relkind = 'S'");
        Assert.NotNull(oid);

        // Hand-built node intentionally includes the zero-increment case.
        var migration = MigrationContribution.Of(
            "0100_borrowed_sequence", Reversibility.Reversible,
            [new CreateSequence("s", start, increment)]);

        await MigrationRunner.RunAsync(
            scratch.Db.DataSource, scratch.Db.Provider, [migration]);

        Assert.Equal("100", await scratch.ScalarAsync("SELECT nextval('public.s')"));

        await MigrationRunner.RevertAsync(
            scratch.Db.DataSource, scratch.Db.Provider, migration);

        // Check identity before querying the sequence: HEAD fails here because
        // it dropped the pre-existing object.
        Assert.Equal(oid, await scratch.ScalarAsync(
            "SELECT oid::text FROM pg_catalog.pg_class " +
            "WHERE oid = pg_catalog.to_regclass('public.s') AND relkind = 'S'"));
        Assert.Equal("101", await scratch.ScalarAsync("SELECT nextval('public.s')"));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations " +
            "WHERE version = '0100_borrowed_sequence'"));
    }

    // L7: MAJOR, INTRODUCED.
    // src/Sql/StandardSerializer.Ddl.cs:197
    // Smallest fix: IF NOT EXISTS may skip only an actual sequence in the
    // creation namespace; refuse a relation of another kind.
    [SkippableTheory(Skip = Held)]
    [InlineData("CREATE TABLE s(id integer)", "r")]
    [InlineData(
        "CREATE TABLE backing(id integer); CREATE INDEX s ON backing(id)", "i")]
    [InlineData("CREATE VIEW s AS SELECT 1 AS id", "v")]
    public async Task A_non_sequence_relation_cannot_satisfy_CreateSequence(
        string setup, string expectedKind)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(setup);

        var oid = await scratch.ScalarAsync(
            "SELECT oid::text FROM pg_catalog.pg_class " +
            "WHERE oid = pg_catalog.to_regclass('public.s')");
        Assert.NotNull(oid);

        var migration = MigrationContribution.Of(
            "0100_wrong_relation", Reversibility.Reversible,
            [
                new CreateTable("made", NodeList.Of(
                    [new ColumnDef("id", new TypeRef(ColumnType.Int64))])),
                new CreateSequence("s"),
            ]);

        var refusal = await Record.ExceptionAsync(() =>
            MigrationRunner.RunAsync(
                scratch.Db.DataSource, scratch.Db.Provider, [migration]));

        // HEAD succeeds and records the version, without creating any sequence.
        Assert.NotNull(refusal);
        Assert.Equal(expectedKind, await scratch.ScalarAsync(
            "SELECT relkind::text FROM pg_catalog.pg_class WHERE oid = " + oid));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_catalog.pg_class " +
            "WHERE oid = pg_catalog.to_regclass('public.made')"));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_catalog.pg_class " +
            "WHERE oid = pg_catalog.to_regclass('public.s') AND relkind = 'S'"));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations " +
            "WHERE version = '0100_wrong_relation'"));
    }
}
