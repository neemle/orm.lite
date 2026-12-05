using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// Provenance (ORML-365, QA, round 1, findings F-QA-1 and F-QA-2): the write reservation is still held when the ANALYZE
// or REINDEX statement starts, not only when the table check ends, and a name that holds LIKE wildcards is not the
// table it would match.
public sealed class SqliteTableScopeQaTests
{
    [Theory(DisplayName = "the write reservation is still held when the ANALYZE or REINDEX statement starts")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reservation_is_held_when_the_statement_starts(bool analyze)
    {
        await using var db = await SqliteDatabase.JournalAsync(busyTimeoutSeconds: 2);
        await db.ExecAsync("CREATE TABLE a(v INTEGER); CREATE INDEX ix_a ON a(v); CREATE TABLE b(w INTEGER);"
            + "INSERT INTO a VALUES (1),(2); INSERT INTO b VALUES (1),(2);");
        var committed = false;
        var blocked = false;

        async Task TryReplaceAtStatementStart()
        {
            await using var writer = new SqliteConnection(db.Raw + ";Default Timeout=1");
            await writer.OpenAsync();
            try
            {
                await Sql.ExecAsync(writer, "BEGIN IMMEDIATE; DROP TABLE a; CREATE INDEX a ON b(w); COMMIT;");
                committed = true;
            }
            catch (SqliteException error) when (error.SqliteErrorCode is 5 or 6)
            {
                blocked = true;
            }
        }

        await using var source = new StartHookSource(db.Raw, TryReplaceAtStatementStart);
        await using var context = new OrmContext(source, SqliteProvider.Instance);

        if (analyze) await context.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("a") });
        else await context.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("a") });

        Assert.True(blocked, "the other connection was not blocked when the statement started.");
        Assert.False(committed);
        Assert.Equal(1L, await db.LongAsync("SELECT count(*) FROM sqlite_schema WHERE type='table' AND name='a'"));
    }

    [Theory(DisplayName = "a name that holds LIKE wildcards is not the table it would match: " +
        "both operations refuse it")]
    [InlineData("t%")]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("T_")]
    public async Task Wildcard_names_are_not_the_table(string name)
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE TABLE t1(v INTEGER); CREATE TABLE t(v INTEGER); CREATE TABLE x(v INTEGER);");

        var analyze = await Assert.ThrowsAsync<SqliteException>(
            () => db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table(name) }));
        var reindex = await Assert.ThrowsAsync<SqliteException>(
            () => db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table(name) }));

        Assert.Equal("SQLite Error 1: 'no such table: main." + name + "'.", analyze.Message);
        Assert.Equal("SQLite Error 1: 'no such table: main." + name + "'.", reindex.Message);
        Assert.Empty(db.Sink.Maintenance);
    }

    private sealed class StartHookSource(string connectionString, Func<Task> atStatementStart) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() =>
            new StartHookConnection(connectionString, atStatementStart);
    }

    private sealed class StartHookConnection(string connectionString, Func<Task> atStatementStart)
        : SqliteConnection(connectionString)
    {
        public override SqliteCommand CreateCommand()
        {
            using var defaults = base.CreateCommand();
            return new StartHookCommand(atStatementStart)
            {
                Connection = this,
                CommandTimeout = defaults.CommandTimeout,
                Transaction = defaults.Transaction,
            };
        }
    }

    private sealed class StartHookCommand(Func<Task> atStatementStart) : SqliteCommand
    {
        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(
            CommandBehavior behavior, CancellationToken cancellationToken)
        {
            if (CommandText.StartsWith("ANALYZE", StringComparison.Ordinal)
                || CommandText.StartsWith("REINDEX", StringComparison.Ordinal))
                await atStatementStart();
            return await base.ExecuteDbDataReaderAsync(behavior, cancellationToken);
        }
    }
}
