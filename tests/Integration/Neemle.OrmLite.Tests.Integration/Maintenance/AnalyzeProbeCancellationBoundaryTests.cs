// Provenance (ORML-155, FULL, round 2): reviewer-authored, placed unchanged except this header and the one trigger
// edit of ORML-365 (section 701.1, Architecture Decision b9aec310 E4): the hook fires when the table check completes,
// which is now the catalog statement run as a scalar, where it fired on the removed probe SELECT run as a non-query.
// Every assertion is unedited. The test is ACTIVE (section 803.8) and has no allow-list line: it must run. It is
// witnessed in tests/integration-rest-witness.txt.
using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class AnalyzeProbeCancellationBoundaryTests
{
    private const string Probe = "SELECT 1 FROM main.sqlite_schema WHERE type IN ('table', 'view') "
        + "AND name = $table COLLATE NOCASE LIMIT 1";
    private const string Analyze = "ANALYZE main.\"a\"";

    // MINOR; INTRODUCED: the new inter-command boundary does not check
    // cancellation before dispatching ANALYZE.
    //
    // Exact input: an existing ordinary table a; the probe's successful
    // ExecuteNonQueryAsync completion cancels the caller's token.
    //
    // HEAD still invokes the driver's ANALYZE execution method. The real
    // driver rejects the cancelled token, so this does NOT claim statistics
    // are written. It tests the requested stronger no-dispatch invariant.
    //
    // Smallest fix: ct.ThrowIfCancellationRequested() after ProbeAsync and
    // before CommandAsync in AnalyzeAsync's RunAsync callback.
    [Fact]
    public async Task Cancellation_at_probe_completion_prevents_analyze_dispatch()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("""
            CREATE TABLE a(v INTEGER);
            INSERT INTO a VALUES (1), (2);
            ANALYZE main;
            DELETE FROM sqlite_stat1;
            """);

        using var cancellation = new CancellationTokenSource();
        await using var source = new HookSource(db.Raw, cancellation);
        await using var context = new OrmContext(source, SqliteProvider.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            context.Maintenance.AnalyzeAsync(
                new AnalyzeRequest { Table = Sql.Table("a") },
                cancellation.Token));

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal(1, source.ProbeCompletions);
        Assert.Equal(0L, await db.LongAsync(
            "SELECT count(*) FROM sqlite_stat1"));

        // HEAD fails here: the count is 1, although SQLite rejects execution.
        Assert.Equal(0, source.AnalyzeDispatches);
    }

    private sealed class HookSource(
        string connectionString,
        CancellationTokenSource cancellation) : DbDataSource
    {
        internal int ProbeCompletions { get; private set; }
        internal int AnalyzeDispatches { get; private set; }

        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() =>
            new HookConnection(
                connectionString,
                () =>
                {
                    ProbeCompletions++;
                    cancellation.Cancel();
                },
                () => AnalyzeDispatches++);
    }

    private sealed class HookConnection(
        string connectionString,
        Action afterProbe,
        Action onAnalyze) : SqliteConnection(connectionString)
    {
        public override SqliteCommand CreateCommand()
        {
            using var defaults = base.CreateCommand();
            return new HookCommand(afterProbe, onAnalyze)
            {
                Connection = this,
                CommandTimeout = defaults.CommandTimeout,
                Transaction = defaults.Transaction
            };
        }
    }

    private sealed class HookCommand(
        Action afterProbe,
        Action onAnalyze) : SqliteCommand
    {
        public override async Task<int> ExecuteNonQueryAsync(
            CancellationToken cancellationToken)
        {
            var result = await base.ExecuteNonQueryAsync(cancellationToken);
            if (CommandText == Probe)
                afterProbe();

            return result;
        }

        public override async Task<object?> ExecuteScalarAsync(
            CancellationToken cancellationToken)
        {
            var result = await base.ExecuteScalarAsync(cancellationToken);
            if (CommandText == Probe)
                afterProbe();

            return result;
        }

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
            CommandBehavior behavior,
            CancellationToken cancellationToken)
        {
            if (CommandText == Analyze)
                onAnalyze();

            // Preserve the actual driver's cancellation behavior.
            return base.ExecuteDbDataReaderAsync(behavior, cancellationToken);
        }
    }
}
