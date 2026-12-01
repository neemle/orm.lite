using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.1: the VACUUM, ANALYZE, REINDEX and integrity-check capabilities of both providers, in code and in the manifests
// the packages ship.
public sealed class MaintenanceManifestOperationsTests
{
    public static TheoryData<Capability, Support, Support> Levels() => new()
    {
        { Capability.Vacuum, Support.Native, Support.Native },
        { Capability.Analyze, Support.Native, Support.Native },
        { Capability.Reindex, Support.Native, Support.Native },
        { Capability.IntegrityCheck, Support.Native, Support.None },
    };

    [Theory(DisplayName = "SQLite and PostgreSQL declare each of these maintenance capabilities at its level, in code" +
        " and in their manifest")]
    [MemberData(nameof(Levels))]
    public void Declared(Capability capability, Support sqlite, Support postgres)
    {
        Assert.Equal(sqlite, SqliteProvider.Instance.Capabilities.Of(capability));
        Assert.Equal(postgres, PostgresProvider.Instance.Capabilities.Of(capability));
        Assert.Contains(capability + "=" + sqlite, Manifest("Sqlite", "sqlite"));
        Assert.Contains(capability + "=" + postgres, Manifest("Postgres", "postgres"));
    }

    private static string[] Manifest(string folder, string provider) =>
        File.ReadAllLines(Path.Combine(Repository.Root, "src", folder, "assets",
            "ormlite.capabilities." + provider + ".txt"));
}
