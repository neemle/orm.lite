using System.Data.Common;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// The SQLite hook against a connection that is never opened: the single-writer gate and the unit connection's wait are
// observable, and a begin that cannot succeed is the failure path. The begin that does succeed, against a real file, is
// the Integration tier's.
public sealed class SqliteMigrationUnitTests
{
    private static (DbDataSource Source, DbConnection Connection) Unopened()
    {
        var path = Path.Combine(Path.GetTempPath(), "ormlite-unit-never-opened-" + Guid.NewGuid().ToString("N") + ".db");
        var source = SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", Path = path }, DbLaneKind.Request);
        return (source, source.CreateConnection());
    }

    [Fact(DisplayName = "a begin that fails gives the writer gate and the connection's wait back, whatever the unit declared")]
    public async Task A_failed_begin_puts_everything_back()
    {
        var provider = new SqliteProvider(TimeSpan.FromSeconds(30));
        var (source, connection) = Unopened();
        var before = connection.CreateCommand().CommandTimeout;

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.BeginMigrationUnitAsync(
            connection, source, new MigrationOptions(TimeSpan.FromMilliseconds(2500), TimeSpan.FromSeconds(1))).AsTask());

        Assert.Equal(before, connection.CreateCommand().CommandTimeout);
        await using var gate = await provider.EnterWriteAsync(source);
        Assert.NotNull(gate);
    }

    [Fact(DisplayName = "an ordinary begin that fails gives the writer gate back, as a unit's does")]
    public async Task A_failed_ordinary_begin_gives_the_gate_back()
    {
        var provider = new SqliteProvider(TimeSpan.FromSeconds(30));
        var (source, connection) = Unopened();

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.BeginTransactionAsync(connection, source).AsTask());

        await using var gate = await provider.EnterWriteAsync(source);
        Assert.NotNull(gate);
    }

    [Fact(DisplayName = "the lock timeout bounds the wait for the single-writer gate")]
    public async Task The_lock_timeout_bounds_the_gate()
    {
        var provider = new SqliteProvider(TimeSpan.FromSeconds(30));
        var (source, connection) = Unopened();
        await using var held = await provider.EnterWriteAsync(source);
        var waited = System.Diagnostics.Stopwatch.StartNew();

        var refusal = await Assert.ThrowsAnyAsync<DbException>(() => provider.BeginMigrationUnitAsync(
            connection, source, new MigrationOptions(LockTimeout: TimeSpan.FromMilliseconds(150))).AsTask());

        Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), waited.Elapsed.ToString());
        Assert.Contains("0.15 seconds", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a unit that declares only a statement timeout still waits for the gate as long as the provider's busy timeout")]
    public async Task A_statement_timeout_alone_leaves_the_gate_wait()
    {
        var provider = new SqliteProvider(TimeSpan.FromMilliseconds(120));
        var (source, connection) = Unopened();
        await using var held = await provider.EnterWriteAsync(source);

        var refusal = await Assert.ThrowsAnyAsync<DbException>(() => provider.BeginMigrationUnitAsync(
            connection, source, new MigrationOptions(StatementTimeout: TimeSpan.FromSeconds(5))).AsTask());

        Assert.Contains("0.12 seconds", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a unit that declares only a statement timeout leaves the connection's wait as it was")]
    public async Task A_statement_timeout_alone_leaves_the_connection_wait()
    {
        var provider = new SqliteProvider(TimeSpan.FromSeconds(30));
        var (source, connection) = Unopened();
        var before = connection.CreateCommand().CommandTimeout;

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.BeginMigrationUnitAsync(
            connection, source, new MigrationOptions(StatementTimeout: TimeSpan.FromSeconds(5))).AsTask());

        Assert.Equal(before, connection.CreateCommand().CommandTimeout);
    }

    [Fact(DisplayName = "a private in-memory database has no writer gate to take or give back")]
    public async Task A_private_memory_database_has_no_gate()
    {
        var provider = new SqliteProvider(TimeSpan.FromSeconds(30));
        var source = SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=:memory:" }, DbLaneKind.Request);
        var connection = source.CreateConnection();
        var before = connection.CreateCommand().CommandTimeout;

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.BeginMigrationUnitAsync(
            connection, source, new MigrationOptions(LockTimeout: TimeSpan.FromSeconds(1))).AsTask());

        Assert.Equal(before, connection.CreateCommand().CommandTimeout);
    }

    [Fact(DisplayName = "SQLite states MigrationTimeouts as Emulated and PostgreSQL as Native")]
    public void The_capability_levels()
    {
        Assert.Equal(Support.Emulated, SqliteProvider.Instance.Capabilities.Of(Capability.MigrationTimeouts));
        Assert.Equal(Support.Native, Postgres.PostgresProvider.Instance.Capabilities.Of(Capability.MigrationTimeouts));
    }
}
