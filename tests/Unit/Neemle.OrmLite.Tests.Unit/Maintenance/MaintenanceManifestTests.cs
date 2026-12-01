using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.1: the maintenance capabilities of both providers, in code and in the manifests the packages ship.
public sealed class MaintenanceManifestTests
{
    public static TheoryData<Capability, Support, Support> Levels() => new()
    {
        { Capability.Checkpoint, Support.Native, Support.None },
        { Capability.ExclusiveMaintenance, Support.Native, Support.Native },
    };

    [Theory(DisplayName = "SQLite and PostgreSQL declare each maintenance capability at its level, in code and in" +
        " their manifest")]
    [MemberData(nameof(Levels))]
    public void Declared(Capability capability, Support sqlite, Support postgres)
    {
        Assert.Equal(sqlite, SqliteProvider.Instance.Capabilities.Of(capability));
        Assert.Equal(postgres, PostgresProvider.Instance.Capabilities.Of(capability));
        Assert.Contains(capability + "=" + sqlite, Manifest("Sqlite", "sqlite"));
        Assert.Contains(capability + "=" + postgres, Manifest("Postgres", "postgres"));
    }

    [Fact(DisplayName = "the manifests name no removed engine capability")]
    public void Nothing_removed_remains()
    {
        foreach (var lines in new[] { Manifest("Sqlite", "sqlite"), Manifest("Postgres", "postgres") })
            Assert.DoesNotContain(lines, l => l.StartsWith("WalCheckpoint=", StringComparison.Ordinal)
                || l.StartsWith("VacuumFull=", StringComparison.Ordinal) || l.StartsWith("VacuumTable=",
                    StringComparison.Ordinal)
                || l.StartsWith("ReindexConcurrently=", StringComparison.Ordinal));
    }

    private static string[] Manifest(string folder, string provider) =>
        File.ReadAllLines(Path.Combine(Repository.Root, "src", folder, "assets",
            "ormlite.capabilities." + provider + ".txt"));
}
