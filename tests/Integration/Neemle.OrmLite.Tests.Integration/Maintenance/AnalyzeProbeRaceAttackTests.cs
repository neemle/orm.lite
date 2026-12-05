// Provenance (ORML-155, FULL, round 1): reviewer-authored, placed unchanged except this header, the removal of the
// Skip constant with its use (the test was HELD, section 803.8, until ORML-365 delivered the design), and the one
// trigger edit of ORML-365 (section 701.1, Architecture Decision b9aec310 E3): the hook fires after the table check,
// which is now the catalog statement run as a scalar, where it fired after the removed probe SELECT run as a
// non-query. Every assertion and the replacement body are unedited.
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class AnalyzeProbeRaceAttackTests
{
    private const string Probe = "SELECT 1 FROM main.sqlite_schema WHERE type IN ('table', 'view') "
        + "AND name = $table COLLATE NOCASE LIMIT 1";

    // L2: MAJOR, PRE-EXISTING, explicitly accepted/out of scope.
    // The assertion forbids statistics for the replacement index.
    [Fact]
    public async Task Replacement_between_probe_and_analyze_must_not_retarget()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("""
            CREATE TABLE a(v INTEGER);
            CREATE TABLE b(w INTEGER);
            INSERT INTO b VALUES (1), (2);
            ANALYZE main;
            DELETE FROM sqlite_stat1;
            """);

        var attempted = false;
        var committed = false;
        var blocked = false;

        async Task ReplaceAfterProbe()
        {
            attempted = true;
            await using var writer = await db.RawAsync();
            await using var command = writer.CreateCommand();
            command.CommandTimeout = 1;
            command.CommandText = """
                BEGIN IMMEDIATE;
                DROP TABLE a;
                CREATE INDEX a ON b(w);
                COMMIT;
                """;

            try
            {
                await command.ExecuteNonQueryAsync();
                committed = true;
            }
            catch (SqliteException error)
                when (error.SqliteErrorCode is 5 or 6)
            {
                // A fix that holds a database write reservation may prevent
                // the replacement. Closing writer rolls back any open txn.
                blocked = true;
            }
        }

        await using var source = new HookSource(db.Raw, ReplaceAfterProbe);
        await using var context = new OrmContext(source, SqliteProvider.Instance);

        var error = await Record.ExceptionAsync(() =>
            context.Maintenance.AnalyzeAsync(
                new AnalyzeRequest { Table = Sql.Table("a") }));

        Assert.True(attempted, "The real probe never reached the hook.");
        Assert.True(committed || blocked,
            "The replacement neither committed nor encountered a database lock.");
        if (error is not null)
        {
            // A protected snapshot may legitimately reject the operation.
            Assert.IsType<SqliteException>(error);
        }

        // HEAD fails here: actual row is b|a|2 1.
        Assert.Empty(await db.DumpAsync("""
            SELECT tbl, idx, stat FROM sqlite_stat1
            WHERE tbl = 'b' AND idx = 'a'
            """));
    }

    // All hooks are reached through public DbDataSource/DbConnection/
    // DbCommand overrides and the public OrmContext constructor.
    private sealed class HookSource(
        string connectionString,
        Func<Task> afterProbe) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() =>
            new HookConnection(connectionString, afterProbe);
    }

    private sealed class HookConnection(
        string connectionString,
        Func<Task> afterProbe) : SqliteConnection(connectionString)
    {
        public override SqliteCommand CreateCommand()
        {
            using var defaults = base.CreateCommand();
            return new HookCommand(afterProbe)
            {
                Connection = this,
                CommandTimeout = defaults.CommandTimeout,
                Transaction = defaults.Transaction
            };
        }
    }

    private sealed class HookCommand(Func<Task> afterProbe) : SqliteCommand
    {
        public override async Task<int> ExecuteNonQueryAsync(
            CancellationToken cancellationToken)
        {
            var result = await base.ExecuteNonQueryAsync(cancellationToken);
            if (CommandText == Probe)
            {
                // ExecuteNonQuery has finished consuming/disposal of its
                // reader. Await the other connection's commit before return.
                await afterProbe();
            }
            return result;
        }

        public override async Task<object?> ExecuteScalarAsync(
            CancellationToken cancellationToken)
        {
            var result = await base.ExecuteScalarAsync(cancellationToken);
            if (CommandText == Probe)
            {
                // The table check has finished; await the other connection's
                // commit (or its refusal) before the ANALYZE is sent.
                await afterProbe();
            }
            return result;
        }
    }
}
