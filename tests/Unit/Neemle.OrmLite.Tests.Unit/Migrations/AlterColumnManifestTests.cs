using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-282 on the Unit tier: the capability's level in code and in the manifests the packages ship, its place at the end
// of the enum that a merge keeps, the documentation that states the conversion table, and the schema sync that stays
// away from the operation.
public sealed class AlterColumnManifestTests
{
    private static string[] Manifest(string folder, string provider) =>
        File.ReadAllLines(Path.Combine(Repository.Root, "src", folder, "assets", "ormlite.capabilities." + provider + ".txt"));

    private static string Doc(string name) => File.ReadAllText(Path.Combine(Repository.Root, "docs", name));

    [Fact(DisplayName = "PostgreSQL holds AlterColumn Native and SQLite Emulated, in code and in the shipped manifests, and the manifests list every capability in enum order")]
    public void Declared()
    {
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.AlterColumn));
        Assert.Equal(Support.Emulated, SqliteProvider.Instance.Capabilities.Of(Capability.AlterColumn));
        Assert.Contains("AlterColumn=Native", Manifest("Postgres", "postgres"));
        Assert.Contains("AlterColumn=Emulated", Manifest("Sqlite", "sqlite"));
        Assert.Equal(PostgresProvider.Instance.Capabilities.Manifest(), Manifest("Postgres", "postgres"));
        Assert.Equal(SqliteProvider.Instance.Capabilities.Manifest(), Manifest("Sqlite", "sqlite"));
    }

    [Fact(DisplayName = "AlterColumn is a name and is never a persisted number: a capability appended after it moves nothing the manifests say")]
    public void Named()
    {
        Assert.Contains(nameof(Capability.AlterColumn), Enum.GetNames<Capability>());
        var names = Enum.GetNames<Capability>();
        // Pinned by its successor (ORML-141 appends ExclusiveMaintenance), so a later append moves nothing here.
        Assert.Equal(nameof(Capability.AlterColumn), names[Array.IndexOf(names, nameof(Capability.ExclusiveMaintenance)) - 1]);
    }

    [Fact(DisplayName = "the matrix row and the migrations guide state the conversion table, the refusal reasons, the key parity gap and the rollback class")]
    public void Documented()
    {
        var providers = Doc("providers.md");
        var migrations = Doc("migrations.md");

        Assert.Contains("| `AlterColumn` |", providers, StringComparison.Ordinal);
        Assert.Contains("### Change a column", migrations, StringComparison.Ordinal);
        foreach (var fact in new[] { "Int32", "Int64", "Uuid", "Decimal", "primary key", "Unknown", "Raw", "LockTimeout", "StatementTimeout", "rebuild", "ManualRequired" })
            Assert.Contains(fact, migrations, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the schema sync names no AlterColumn: a type, nullability or default difference stays manual")]
    public void Schema_sync_stays_away()
    {
        foreach (var folder in new[] { "Runtime", "Sql", "Sqlite", "Postgres" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Repository.Root, "src", folder, "SchemaDiff"), "*.cs", SearchOption.AllDirectories))
                Assert.DoesNotContain("AlterColumn", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Contains("ManualRequired", Doc("migrations.md"), StringComparison.Ordinal);
    }
}
