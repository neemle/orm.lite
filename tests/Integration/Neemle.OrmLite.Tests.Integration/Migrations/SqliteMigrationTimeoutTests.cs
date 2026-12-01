using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-276 on real SQLite files: a limit declared by a migration bounds that migration's unit, and nothing else.
public sealed class SqliteMigrationTimeoutTests
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private static OrmLiteOptions Options(string connectionString) =>
        new() { Provider = "sqlite", ConnectionString = connectionString };

    private static Task RunAsync(string connectionString, params MigrationContribution[] all) =>
        RunAsync(connectionString, new CapturingSource(connectionString), all);

    private static Task RunAsync(string connectionString, CapturingSource source, params MigrationContribution[] all) =>
        MigrationRunner.RunAsync(source, SqliteProviderFactory.Instance.CreateProvider(Options(connectionString)), all);

    // The data source of a run, remembering the connection the run used so the test can read it after the run.
    private sealed class CapturingSource(string connectionString) : DbDataSource
    {
        private readonly DbDataSource _inner =
            SqliteProviderFactory.Instance.CreateDataSource(Options(connectionString), DbLaneKind.Request);

        public SqliteConnection Connection { get; private set; } = null!;

        public override string ConnectionString => _inner.ConnectionString;

        protected override DbConnection CreateDbConnection() => Connection = (SqliteConnection)_inner.CreateConnection();
    }

    private static async Task<SqliteConnection> OpenAsync(string connectionString)
    {
        var connection = new SqliteConnection(connectionString + ";Pooling=False");
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<long> RecordedAsync(string connectionString, string version)
    {
        await using var connection = await OpenAsync(connectionString);
        return await MigrationRuns.ScalarAsync(
            connection, $"SELECT count(*) FROM schema_migrations WHERE version = '{version}'");
    }

    [Fact(DisplayName = "a unit that declares both options applies and records its version, on a private in-memory database that has no writer gate")]
    public async Task A_declaring_unit_applies_on_a_database_with_no_gate()
    {
        var connectionString = "Data Source=:memory:";
        var options = new MigrationOptions(OneSecond, TimeSpan.FromSeconds(5));
        var source = SqliteProviderFactory.Instance.CreateDataSource(Options(connectionString), DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(Options(connectionString));

        await MigrationRunner.RunAsync(source, provider, [
            MigrationRuns.Plan("0100_a", "sqlite", options, "CREATE TABLE made (x INTEGER)"),
            MigrationRuns.Plan("0200_b", "sqlite", null, "INSERT INTO made VALUES (1)"),
        ]);
    }

    [Fact(DisplayName = "a lock wait over the declared lock timeout fails the unit within the limit, rolls it back and leaves no history row; the next run applies it")]
    public async Task A_lock_wait_over_the_limit_fails_and_rolls_back()
    {
        using var files = new SqliteFiles();
        var connectionString = "Data Source=" + files.Path("lock.db");
        await RunAsync(connectionString, MigrationRuns.Plan("0001_seed", "sqlite", null, "CREATE TABLE seeded (x INTEGER)"));
        await using var holder = await OpenAsync(connectionString);
        var waiting = MigrationRuns.Plan(
            "0100_waits", "sqlite", new MigrationOptions(LockTimeout: OneSecond), "CREATE TABLE made (x INTEGER)");

        var clock = new Stopwatch();
        var failing = new CapturingSource(connectionString);
        var refusal = await Record.ExceptionAsync(async () =>
        {
            await RunAsync(connectionString, failing, MigrationRuns.Before(waiting, () =>
            {
                SqliteFiles.ExecAsync(holder, "BEGIN IMMEDIATE").GetAwaiter().GetResult();
                clock.Start();
            }));
        });
        clock.Stop();
        await SqliteFiles.ExecAsync(holder, "ROLLBACK");

        var failure = Assert.IsType<SqliteException>(refusal);
        Assert.Equal(5, failure.SqliteErrorCode);
        MigrationRuns.AssertCutAt(clock.Elapsed, OneSecond);
        Assert.Equal(30, failing.Connection.DefaultTimeout);
        Assert.Equal(30, failing.Connection.CreateCommand().CommandTimeout);
        Assert.Equal(0, await RecordedAsync(connectionString, "0100_waits"));
        await using (var check = await OpenAsync(connectionString))
            Assert.Equal(0, await MigrationRuns.ScalarAsync(check, "SELECT count(*) FROM sqlite_master WHERE name = 'made'"));

        await RunAsync(connectionString, waiting);

        Assert.Equal(1, await RecordedAsync(connectionString, "0100_waits"));
    }

    [Fact(DisplayName = "the wait a unit declared is put back when it commits, and the unit after it, which declares nothing, runs as it always did")]
    public async Task The_connection_keeps_its_ordinary_wait()
    {
        using var files = new SqliteFiles();
        var connectionString = "Data Source=" + files.Path("restore.db");
        var source = new CapturingSource(connectionString);

        await RunAsync(
            connectionString, source,
            MigrationRuns.Plan("0100_short", "sqlite", new MigrationOptions(LockTimeout: OneSecond, StatementTimeout: TimeSpan.FromSeconds(5)), "CREATE TABLE a (x INTEGER)"),
            MigrationRuns.Plan("0200_plain", "sqlite", null, "CREATE TABLE b (x INTEGER)"));

        Assert.Equal(30, source.Connection.DefaultTimeout);
        Assert.Equal(30, source.Connection.CreateCommand().CommandTimeout);
        Assert.Equal(1, await RecordedAsync(connectionString, "0100_short"));
        Assert.Equal(1, await RecordedAsync(connectionString, "0200_plain"));
    }

    [Fact(DisplayName = "a statement that waits for a lock longer than the declared statement timeout fails the unit, which rolls back its earlier statements and leaves no history row")]
    public async Task A_statement_wait_over_the_limit_fails_and_rolls_back()
    {
        using var files = new SqliteFiles();
        var connectionString = "Data Source=" + files.Path("statement.db") + ";Cache=Shared";
        await RunAsync(connectionString, MigrationRuns.Plan("0001_seed", "sqlite", null, "CREATE TABLE guarded (x INTEGER)"));
        await using var holder = await OpenAsync(connectionString);
        await SqliteFiles.ExecAsync(holder, "BEGIN");
        await MigrationRuns.ScalarAsync(holder, "SELECT count(*) FROM guarded");
        var waiting = MigrationRuns.Plan(
            "0100_statement", "sqlite", new MigrationOptions(StatementTimeout: OneSecond),
            "CREATE TABLE marker (x INTEGER)", "DROP TABLE guarded");

        var clock = Stopwatch.StartNew();
        var refusal = await Record.ExceptionAsync(() => RunAsync(connectionString, waiting));
        clock.Stop();
        await SqliteFiles.ExecAsync(holder, "ROLLBACK");

        Assert.IsType<SqliteException>(refusal);
        MigrationRuns.AssertCutAt(clock.Elapsed, OneSecond);
        Assert.Equal(0, await RecordedAsync(connectionString, "0100_statement"));
        await using var check = await OpenAsync(connectionString);
        Assert.Equal(0, await MigrationRuns.ScalarAsync(check, "SELECT count(*) FROM sqlite_master WHERE name = 'marker'"));
        Assert.Equal(1, await MigrationRuns.ScalarAsync(check, "SELECT count(*) FROM sqlite_master WHERE name = 'guarded'"));
    }
}
