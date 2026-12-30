using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Corpus;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Nodes;

// ORML-21 slice S5 (owner decision D1): the version name of the index reconcile is the same whichever providers are
// loaded, and a PostgreSQL database that carries the name built from rendered text runs the renamed install once and
// not again.
public sealed class MigrationIdentityUpgradeTests
{
    private const string Insert = "INSERT INTO \"schema_migrations\"";

    public MigrationIdentityUpgradeTests() => ProviderRegistry.Register(PostgresProvider.Instance);

    // The values that tests/Unit/Neemle.OrmLite.Tests.Unit.Ports/MigrationIdentityTests.cs pins in a process with no
    // provider.
    private const string IndexSetHashOfDocs = "b590ddf4256c5bca";

    private static EntityDescriptor Doc() =>
        EntityDescriptor.Of("global::T.Doc", "docs", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("TenantId", "tenant_id", ColumnType.Uuid, false, false)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .Index("ix_docs_name", true, true, "name")
            .SoftDelete("DeletedAt", "deleted_at", "doc")
            .Tenant("tenant_id");

    private static string OldIndexVersion(OrmSchema schema) =>
        OrmSchema.ReconcilePrefix + schema.Token + "_"
        + OrmSchema.StableHash(DdlCompiler.Render(schema.Indexes(), PostgresProvider.Instance));

    private static string VersionStarting(OrmSchema schema, string prefix) =>
        schema.Contributions().Single(c => c.Version.StartsWith(prefix, StringComparison.Ordinal)).Version;

    private static async Task<List<string>> RunAsync(OrmSchema schema, IEnumerable<string> applied)
    {
        var log = new RecordingLog();
        var rows = applied.Select(v => new object?[] { v }).ToArray();
        var script = new RecordingScript()
            .WhenContains("schema_migrations", ScriptedResult.OfRows([typeof(string)], rows));
        var source = new RecordingDataSource(log, "primary", script);
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, schema.Contributions());
        return log.Lines.ToList();
    }

    private static bool Records(string line, string version) =>
        line.Contains(Insert, StringComparison.Ordinal)
        && line.Contains("@v = String \"" + version + "\"", StringComparison.Ordinal);

    [Fact(DisplayName = "with the PostgreSQL provider loaded the index-set identity is "
        + "the value of a process with no provider")]
    public void The_identity_is_the_same_with_the_provider_loaded()
    {
        Assert.NotNull(ProviderRegistry.Find("postgres"));
        Assert.Equal(IndexSetHashOfDocs, OrmSchema.Of("Tok", Doc()).IndexSetHash);
    }

    [Fact(DisplayName = "the reconcile version is renamed: the name built from rendered "
        + "text differs from the structural one")]
    public void The_versions_are_renamed()
    {
        var schema = OrmSchema.Of("Tok", Doc());

        Assert.NotEqual(OldIndexVersion(schema), VersionStarting(schema, OrmSchema.ReconcilePrefix));
    }

    [Fact(DisplayName = "a database that carries the old reconcile name runs the renamed "
        + "install once, adds one version row and leaves the old rows alone")]
    public async Task An_upgraded_database_runs_the_renamed_installs_once()
    {
        var schema = OrmSchema.Of("Tok", Doc());
        var applied = new[]
        {
            "0000_baseline_Tok", "0001_orm_indexes_Tok", OldIndexVersion(schema),
        };

        var log = await RunAsync(schema, applied);

        var inserts = log.Where(l => l.Contains(Insert, StringComparison.Ordinal)).ToList();
        var insert = Assert.Single(inserts);
        Assert.True(Records(insert, VersionStarting(schema, OrmSchema.ReconcilePrefix)));
        Assert.DoesNotContain(log, l => l.Contains("DELETE FROM \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "the second run after the upgrade is a no-op: no install statement and no version row")]
    public async Task The_second_run_after_the_upgrade_applies_nothing()
    {
        var schema = OrmSchema.Of("Tok", Doc());
        var applied = schema.Contributions().Select(c => c.Version)
            .Append(OldIndexVersion(schema));

        var log = await RunAsync(schema, applied);

        Assert.DoesNotContain(log, l => l.Contains(Insert, StringComparison.Ordinal));
        Assert.DoesNotContain(log, l => l.Contains("$reconcile$", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "the renamed install is a re-runnable statement: every index it writes is "
        + "created only when missing")]
    public void The_renamed_installs_are_idempotent_statements()
    {
        var schema = OrmSchema.Of("Tok", Doc());
        var reconcile = string.Join("\n", schema.Contributions().Single(
            c => c.Version == VersionStarting(schema, OrmSchema.ReconcilePrefix)).Render(PostgresProvider.Instance));

        Assert.Contains("CREATE UNIQUE INDEX IF NOT EXISTS \"ix_docs_name\"", reconcile, StringComparison.Ordinal);
    }
}
