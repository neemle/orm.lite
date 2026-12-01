// Provenance (ORML-155, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. The test is HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: a concurrent DROP TABLE and
// CREATE INDEX between the probe and the ANALYZE is the pre-existing window of the parent too; ORML-365 owes the design.
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class AnalyzeProbeRaceAttackTests
{
    private const string Held = "HELD (section 803.8): ORML-365 owes a design in which a concurrent DROP TABLE and CREATE "
        + "INDEX cannot retarget the ANALYZE (ORML-155 FULL round 1, finding L2).";

    private const string Probe = "SELECT 1 FROM main.\"a\" LIMIT 0";

    // L2: MAJOR, PRE-EXISTING, explicitly accepted/out of scope.
    // The assertion forbids statistics for the replacement index.
    [Fact(Skip = Held)]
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
    }
}
