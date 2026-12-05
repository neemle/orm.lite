using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// ORML-364, ORML-365: the REINDEX twin of AnalyzeProbeRaceAttackTests. The hook runs after the table check, inside the
// call's transaction, and a second connection tries to drop the table and create an index of its name on another table.
public sealed class ReindexGuardRaceTests
{
    private const string Check = "SELECT 1 FROM main.sqlite_schema WHERE type IN ('table', 'view') "
        + "AND name = $table COLLATE NOCASE LIMIT 1";

    [Fact(DisplayName = "a replacement committed by another connection after the check cannot retarget the " +
        "REINDEX: the call holds the write reservation")]
    public async Task Replacement_between_check_and_reindex_cannot_retarget()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("""
            CREATE TABLE a(v INTEGER);
            CREATE INDEX ix_a ON a(v);
            CREATE TABLE b(w INTEGER);
            INSERT INTO b VALUES (1), (2);
            """);
        var committed = false;
        var blocked = false;

        async Task ReplaceAfterCheck()
        {
            await using var writer = await db.RawAsync();
            await using var command = writer.CreateCommand();
            command.CommandTimeout = 1;
            command.CommandText = "BEGIN IMMEDIATE; DROP TABLE a; CREATE INDEX a ON b(w); COMMIT;";
            try
            {
                await command.ExecuteNonQueryAsync();
                committed = true;
            }
            catch (SqliteException error) when (error.SqliteErrorCode is 5 or 6)
            {
                blocked = true;
            }
        }

        await using var source = new HookSource(db.Raw, ReplaceAfterCheck);
        await using var context = new OrmContext(source, SqliteProvider.Instance);

        await context.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("a") });

        Assert.True(blocked, "the other connection was not blocked by the call's write reservation.");
        Assert.False(committed);
        Assert.Equal(1L, await db.LongAsync("SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name = 'a'"));
        Assert.Equal(0L, await db.LongAsync("SELECT count(*) FROM sqlite_schema WHERE type = 'index' AND name = 'a'"));
    }

    private sealed class HookSource(string connectionString, Func<Task> afterCheck) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() => new HookConnection(connectionString, afterCheck);
    }

    private sealed class HookConnection(string connectionString, Func<Task> afterCheck)
        : SqliteConnection(connectionString)
    {
        public override SqliteCommand CreateCommand()
        {
            using var defaults = base.CreateCommand();
            return new HookCommand(afterCheck)
            {
                Connection = this,
                CommandTimeout = defaults.CommandTimeout,
                Transaction = defaults.Transaction,
            };
        }
    }

    private sealed class HookCommand(Func<Task> afterCheck) : SqliteCommand
    {
        public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
        {
            var result = await base.ExecuteScalarAsync(cancellationToken);
            if (CommandText == Check) await afterCheck();
            return result;
        }
    }
}
