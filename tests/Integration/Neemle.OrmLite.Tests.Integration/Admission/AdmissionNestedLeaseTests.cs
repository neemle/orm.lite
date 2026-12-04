using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Admission;

// ORML-142 S11 (the library-internal audit, pinned): under the SQLite default of one connection per database no library
// call takes a second lease while it holds the first. Each flow runs on a real SQLite context at the default and must
// finish inside the bound (a nested lease would wait for the first one's place and never come back); afterwards the
// place is free. The flows are the ones the audit read: a unit of work with reads and typed statements on it, a read
// that goes through a relation-loading policy, a stream, and the owned write sites of a typed statement.
public sealed class AdmissionNestedLeaseTests
{
    private static async Task<MemoryDatabase> OpenAsync()
    {
        var db = await MemoryDatabase.OpenAsync();
        await db.ExecAsync("CREATE TABLE governed (id INTEGER PRIMARY KEY, parent_id INTEGER NULL)");
        await db.ExecAsync("INSERT INTO governed VALUES (1, NULL)");
        await db.ExecAsync("CREATE TABLE unit_rows (id TEXT PRIMARY KEY, name TEXT NOT NULL)");
        await db.ExecAsync("INSERT INTO unit_rows VALUES ('a', 'n')");
        return db;
    }

    private static async Task AssertPlaceIsFreeAsync(MemoryDatabase db)
    {
        var open = db.DataSource.OpenConnectionAsync();
        Assert.True(open.IsCompleted, "the place of the database was not returned: the next caller waits");
        await (await open).DisposeAsync();
    }

    [Fact(DisplayName = "a unit of work reads and writes on its own connection with no second lease, and returns the place when it ends")]
    public async Task A_unit_of_work_takes_one_lease()
    {
        await using var db = await OpenAsync();
        await using (var work = await UnitOfWork.BeginAsync(db.Context).Within())
        {
            Assert.Single(await Governance.Query(db.Context).On(work).ToListAsync().Within());
            Assert.Equal(1, await Governance.Query(db.Context).On(work).CountAsync().Within());
            await work.CommitAsync().Within();
        }

        await AssertPlaceIsFreeAsync(db);
    }

    [Fact(DisplayName = "a read through a relation-loading policy takes one lease and returns the place")]
    public async Task A_policy_read_takes_one_lease()
    {
        await using var db = await OpenAsync();

        var rows = await Governance.Query(db.Context).ToListAsync().Within();
        var count = await Governance.Query(db.Context).CountAsync().Within();

        Assert.Single(rows);
        Assert.Equal(1, count);
        await AssertPlaceIsFreeAsync(db);
    }

    [Fact(DisplayName = "a stream takes one lease for its whole life, and a second statement after it ends is admitted")]
    public async Task A_stream_takes_one_lease()
    {
        await using var db = await OpenAsync();
        var seen = 0;

        await foreach (var _ in Governance.Query(db.Context).StreamColumnAsync<long>(x => x.Id)) seen++;

        Assert.Equal(1, seen);
        await AssertPlaceIsFreeAsync(db);
        Assert.Equal(1, await Governance.Query(db.Context).CountAsync().Within());
    }

    [Fact(DisplayName = "the owned write sites of a typed statement (rows, scalar, non-query) each take one lease, one after another")]
    public async Task Typed_statements_take_one_lease()
    {
        await using var db = await OpenAsync();

        await TypedWrites.Rows(db.Context, CancellationToken.None).Within();
        await TypedWrites.Scalar(db.Context, CancellationToken.None).Within();
        await TypedWrites.NonQuery(db.Context, CancellationToken.None).Within();

        await AssertPlaceIsFreeAsync(db);
    }

    [Fact(DisplayName = "a unit of work that is left to wait for the place by a second statement outside it waits until the token fires, with the first lease still held")]
    public async Task A_second_lease_in_one_flow_waits_for_its_token()
    {
        await using var db = await OpenAsync();
        await using var work = await UnitOfWork.BeginAsync(db.Context).Within();
        using var cancel = new CancellationTokenSource();

        var second = db.Context.DataSource.OpenConnectionAsync(cancel.Token).AsTask();
        await Wait.StaysPending(second);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.Within());
        await work.CommitAsync().Within();
    }
}
