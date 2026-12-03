using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class SqliteMaintenancePostDispatchCancellationTests
{
    [Fact]
    public async Task Owned_analyze_opens_no_connection_when_canceled_on_resume()
    {
        await using var db = await SqliteDatabase.JournalAsync().Within();
        var (maintenance, source) = db.With(db.Context.Provider);
        await using var countingSource = source;

        await AssertCanceledOnResumeAsync(maintenance);

        Assert.Equal(0, countingSource.Opens);
        Assert.Empty(db.Sink.Maintenance);

        await maintenance.AnalyzeAsync().Within();
        Assert.Equal(1, countingSource.Opens);
        AssertSuccessfulAnalyze(db.Sink);
    }

    [Fact]
    public async Task Exclusive_analyze_issues_no_command_when_canceled_on_resume()
    {
        await using var db = await SqliteDatabase.JournalAsync().Within();
        var request = new ExclusiveRequest { Timeout = Waits.Bound };
        await using var scope = await db.Maintenance.AcquireExclusiveAsync(request).Within();

        await AssertCanceledOnResumeAsync(scope.Maintenance);

        Assert.Empty(db.Sink.Maintenance);
        await scope.Maintenance.AnalyzeAsync().Within();
        AssertSuccessfulAnalyze(db.Sink);
    }

    private static void AssertSuccessfulAnalyze(MaintenanceSink sink)
    {
        var statement = Assert.Single(sink.Maintenance);
        Assert.Equal(MaintenanceOperation.Analyze, statement.Operation);
        Assert.Null(statement.Error);
    }

    private static async Task AssertCanceledOnResumeAsync(OrmMaintenance maintenance)
    {
        using var cancellation = new CancellationTokenSource();
        var resumed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        var marker = new AsyncLocal<bool>(OnContextChange);

        Assert.False(cancellation.IsCancellationRequested);
        Task pending;
        marker.Value = true;
        try
        {
            // This database-wide ANALYZE sends one diagnosed command, without a table probe.
            pending = maintenance.AnalyzeAsync(ct: cancellation.Token);
        }
        finally
        {
            marker.Value = false;
        }

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.Within());
        Assert.True(resumed.Task.IsCompletedSuccessfully, "The invocation did not enter the marked continuation.");
        Assert.Null(await resumed.Task);
        Assert.Equal(cancellation.Token, error.CancellationToken);

        void OnContextChange(AsyncLocalValueChangedArgs<bool> change)
        {
            // Context entry precedes the continuation body, even if it runs on the invoking thread.
            if (!change.ThreadContextChanged || !change.CurrentValue || Interlocked.Exchange(ref entered, 1) != 0)
                return;

            try
            {
                cancellation.Cancel();
                resumed.TrySetResult(null);
            }
            catch (Exception failure)
            {
                // Report callback failure in the test rather than throwing from a context-change notification.
                resumed.TrySetResult(failure);
            }
        }
    }
}
