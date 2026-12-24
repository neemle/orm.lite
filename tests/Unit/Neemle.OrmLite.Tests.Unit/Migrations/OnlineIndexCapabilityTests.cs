using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class OnlineIndexCapabilityTests
{
    private static readonly CreateIndex Plain = new("ix", "t", [new ColumnRef("c")]);

    private static readonly CreateIndex Online = new("ix", "t", [new ColumnRef("c")]) { Concurrently = true };

    private static readonly MigrationContribution[] Pending =
    [
        MigrationContribution.Of("0100_sql", Reversibility.Irreversible, [new RawSql(null, "SELECT 1")]),
        MigrationContribution.Of("0200_ix", Reversibility.Reversible, [Online]),
    ];

    [Fact(DisplayName = "an index node asks for OnlineIndex only when it is built concurrently")]
    public void Requires()
    {
        Assert.False(Plain.Concurrently);
        Assert.Empty(Plain.Requires());
        Assert.Equal([Capability.OnlineIndex], Online.Requires());
        Assert.NotEqual(Plain, Online);
    }

    [Fact(DisplayName = "PostgreSQL states OnlineIndex Native and SQLite None, in the providers and manifests")]
    public void Providers()
    {
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.OnlineIndex));
        Assert.Equal(Support.None, SqliteProvider.Instance.Capabilities.Of(Capability.OnlineIndex));
        Assert.Contains("OnlineIndex=Native", PostgresProvider.Instance.Capabilities.Manifest());
        Assert.Contains("OnlineIndex=None", SqliteProvider.Instance.Capabilities.Manifest());
    }

    [Fact(DisplayName = "SQLite refuses a concurrent index by name before any command reaches the driver")]
    public async Task Sqlite_refuses()
    {
        var log = new UnitLog();

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.ApplyAsync(
                new UnitSource(log), SqliteProvider.Instance, [new RawSql(null, "SELECT 1"), Online]));

        Assert.Equal("sqlite", refusal.Provider);
        Assert.Equal("CreateIndex", refusal.Node);
        Assert.Equal(Capability.OnlineIndex, refusal.Capability);
        Assert.Equal("t", refusal.Table);
        Assert.Contains("Index 'ix'.", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(log.Lines);
    }

    [Fact(DisplayName = "a run refuses a concurrent index of a later pending migration before any earlier one runs")]
    public async Task A_run_refuses_before_any_pending_migration()
    {
        var driver = new OnlineDriver();
        var provider = new OnlineProvider(driver)
        {
            Capabilities = PostgresProvider.Instance.Capabilities.With(Capability.OnlineIndex, Support.None),
        };

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RunAsync(driver, provider, Pending));

        Assert.Equal(Capability.OnlineIndex, refusal.Capability);
        Assert.DoesNotContain(driver.Lines, line => line.Contains("SELECT 1", StringComparison.Ordinal));
        Assert.DoesNotContain(driver.Lines, line => line.Contains("INSERT INTO", StringComparison.Ordinal));
        Assert.DoesNotContain(driver.Lines, line => line.StartsWith("PLAN", StringComparison.Ordinal));
    }
}
