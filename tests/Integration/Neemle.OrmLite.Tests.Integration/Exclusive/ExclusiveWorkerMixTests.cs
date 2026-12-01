using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Joins;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// QA probe Q15 as a bounded soak on a real SQLite file: readers, units of work that write on their own connection, streams,
// maintenance calls and owned writes loop a fixed number of times while ten acquisitions are made with a Timeout; every
// acquisition is granted (before the writer pass, a unit of work and a writer-first caller made some of them time out), the
// scope runs its own maintenance, and every worker ends cleanly. The only time bounds are the waits' bounds.
public sealed class ExclusiveWorkerMixTests
{
    private const int Iterations = 50;
    private const int Acquisitions = 10;

    [Fact(DisplayName = "ten acquisitions with a Timeout are all granted while readers, units of work, streams, maintenance and" +
        " owned writes run on a SQLite file, and every worker ends without a failure")]
    public async Task Acquisitions_are_granted_amid_a_worker_mix()
    {
        await using var db = await ExclusiveDatabase.OpenAsync("sqlite");
        var context = db.Context;
        var workers = new Dictionary<string, Task>();
        workers["reader"] = Task.Run(async () =>
        {
            for (var n = 0; n < Iterations; n++) await Waits.ReadCountAsync(context);
        });
        for (var i = 0; i < 2; i++)
        {
            var worker = i;
            workers["unit-" + i] = Task.Run(async () =>
            {
                for (var n = 0; n < Iterations; n++)
                {
                    await using var unit = await UnitOfWork.BeginAsync(context);
                    await JoinAuthorOrm.InsertAsync(context, unit.Connection,
                        new JoinAuthor { Id = Guid.NewGuid(), Name = "unit-" + worker + "-" + n });
                    await unit.CommitAsync();
                }
            });
        }
        workers["stream"] = Task.Run(async () =>
        {
            for (var n = 0; n < Iterations; n++)
                await foreach (var author in JoinAuthorOrm.Query(context).OrderBy(a => a.Name).StreamAsync())
                    GC.KeepAlive(author);
        });
        workers["maintenance"] = Task.Run(async () =>
        {
            for (var n = 0; n < Iterations; n++) await context.Maintenance.AnalyzeAsync();
        });
        workers["owned"] = Task.Run(async () =>
        {
            for (var n = 0; n < Iterations; n++)
                await JoinAuthorOrm.InsertAsync(context, new JoinAuthor { Id = Guid.NewGuid(), Name = "owned-" + n });
        });

        for (var n = 0; n < Acquisitions; n++)
        {
            await using var scope = await db.Maintenance
                .AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(10) }).Within();
            await scope.Maintenance.AnalyzeAsync().Within();
        }

        var all = Task.WhenAll(workers.Values);
        if (await Task.WhenAny(all, Task.Delay(Waits.Bound)) != all)
            Assert.Fail("workers still running after the wait bound: "
                + string.Join(", ", workers.Where(w => !w.Value.IsCompleted).Select(w => w.Key))
                + "; thread pool threads " + ThreadPool.ThreadCount + ", queued work items " + ThreadPool.PendingWorkItemCount);
        await all;
        Assert.True(await db.CountAuthorsAsync() >= 3 + 2 * Iterations + Iterations);
    }
}
