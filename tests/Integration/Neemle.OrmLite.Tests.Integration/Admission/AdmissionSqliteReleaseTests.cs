using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Admission;

// ORML-142 S14 (AC-142-04, the cases that need a real engine, on a real SQLite file with the default of one connection per
// database): a unit of work holds the slot from BeginAsync to its end and returns it on commit, rollback, disposal without
// a commit and a failed begin; a real stream returns it however it ends; a reader command closes its connection with its
// reader (CommandBehavior.CloseConnection) and so returns it; and 1,000 mixed iterations leave nothing held.
public sealed class AdmissionSqliteReleaseTests
{
    private static Task<ExclusiveDatabase> Open() => ExclusiveDatabase.OpenAsync("sqlite", defaultAdmission: true);

    // While the held thing lives the read of another flow waits, and once it has ended the read completes.
    private static async Task AssertHeldUntil(ExclusiveDatabase db, Func<Task> end)
    {
        var read = AdmissionEngine.Read(db.Context);
        await Waits.StaysPending(read);
        await end();
        Assert.Equal(3, await read.Within());
    }

    [Fact(DisplayName = "a unit of work holds the slot from BeginAsync until its commit, and the next read is admitted then")]
    public async Task A_committed_unit_returns_the_slot()
    {
        await using var db = await Open();
        var unit = await UnitOfWork.BeginAsync(db.Context).Within();

        await AssertHeldUntil(db, async () =>
        {
            await unit.CommitAsync();
            await unit.DisposeAsync();
        });
    }

    [Fact(DisplayName = "a unit of work whose transaction is rolled back returns the slot when it is disposed")]
    public async Task A_rolled_back_unit_returns_the_slot()
    {
        await using var db = await Open();
        var unit = await UnitOfWork.BeginAsync(db.Context).Within();
        await Waits.ExecAsync(unit.Connection,
            "INSERT INTO it_join_authors (id, name) VALUES ('30000000-0000-0000-0000-000000000009', 'Dune')", unit.Transaction);

        await AssertHeldUntil(db, async () =>
        {
            await unit.Transaction.RollbackAsync();
            await unit.DisposeAsync();
        });
        Assert.Equal(3, await db.CountAuthorsAsync());
    }

    [Fact(DisplayName = "a unit of work disposed without a commit returns the slot")]
    public async Task A_disposed_unit_returns_the_slot()
    {
        await using var db = await Open();
        var unit = await UnitOfWork.BeginAsync(db.Context).Within();

        await AssertHeldUntil(db, () => unit.DisposeAsync().AsTask());
    }

    [Fact(DisplayName = "a unit of work whose begin fails after its connection opened (the writer gate never came) returns the slot")]
    public async Task A_failed_begin_returns_the_slot()
    {
        await using var db = await Open();
        var writer = await db.Context.Provider.EnterWriteAsync(db.Context.DataSource).AsTask().Within();
        using var cancel = new CancellationTokenSource();
        var begin = AdmissionEngine.Flow(() => UnitOfWork.BeginAsync(db.Context, cancel.Token));
        await Waits.StaysPending(begin);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => begin.Within());
        await writer!.DisposeAsync();
        Assert.Equal(3, await AdmissionEngine.Read(db.Context).Within());
    }

    [Fact(DisplayName = "a real stream holds the slot while it is open and returns it when it is disposed early, drained or cancelled")]
    public async Task A_real_stream_returns_the_slot()
    {
        await using var db = await Open();

        var early = JoinAuthorOrm.Query(db.Context).OrderBy(x => x.Name).StreamAsync().GetAsyncEnumerator();
        Assert.True(await early.MoveNextAsync().AsTask().Within());
        await AssertHeldUntil(db, () => early.DisposeAsync().AsTask());

        await using (var drained = JoinAuthorOrm.Query(db.Context).OrderBy(x => x.Name).StreamAsync().GetAsyncEnumerator())
            while (await drained.MoveNextAsync().AsTask().Within()) { }
        Assert.Equal(3, await AdmissionEngine.Read(db.Context).Within());

        using var cancel = new CancellationTokenSource();
        await using (var cancelled = JoinAuthorOrm.Query(db.Context).OrderBy(x => x.Name).StreamAsync()
            .GetAsyncEnumerator(cancel.Token))
        {
            Assert.True(await cancelled.MoveNextAsync().AsTask().Within());
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.MoveNextAsync().AsTask().Within());
        }
        Assert.Equal(3, await AdmissionEngine.Read(db.Context).Within());
    }

    [Fact(DisplayName = "a reader command of the data source closes its connection with its reader, so the slot is back before the command is disposed")]
    public async Task A_reader_command_returns_the_slot_with_its_reader()
    {
        await using var db = await Open();
        var command = db.Context.DataSource.CreateCommand("SELECT count(*) FROM it_join_authors");
        var reader = await command.ExecuteReaderAsync().Within();
        Assert.True(await reader.ReadAsync());

        await AssertHeldUntil(db, async () => await reader.DisposeAsync());

        await command.DisposeAsync();
    }

    [Fact(DisplayName = "1,000 mixed iterations (units of work, streams, reader commands, failing statements and cancelled opens) leave the slot free and exactly one")]
    public async Task A_thousand_mixed_iterations_leave_nothing_held()
    {
        await using var db = await Open();
        var held = new Held();
        for (var i = 0; i < 1_000; i++)
        {
            switch (i % 6)
            {
                case 0:
                    await using (var unit = await UnitOfWork.BeginAsync(db.Context).Within())
                    {
                        using var _ = held.Enter();
                        await unit.CommitAsync();
                    }
                    break;
                case 1:
                    await using (var unit = await UnitOfWork.BeginAsync(db.Context).Within())
                    {
                        using var _ = held.Enter();
                        await unit.Transaction.RollbackAsync();
                    }
                    break;
                case 2:
                    await using (var stream = JoinAuthorOrm.Query(db.Context).StreamAsync().GetAsyncEnumerator())
                    {
                        using var _ = held.Enter();
                        await stream.MoveNextAsync();
                    }
                    break;
                case 3:
                    await using (var command = db.Context.DataSource.CreateCommand("SELECT count(*) FROM it_join_authors"))
                    {
                        using var _ = held.Enter();
                        await using var reader = await command.ExecuteReaderAsync();
                        await reader.ReadAsync();
                    }
                    break;
                case 4:
                    await using (var connection = await db.Context.DataSource.OpenConnectionAsync())
                    {
                        using var _ = held.Enter();
                        await Assert.ThrowsAnyAsync<DbException>(() => Waits.ExecAsync(connection, "SELECT * FROM no_such_table"));
                    }
                    break;
                default:
                    using (var cancel = new CancellationTokenSource())
                    {
                        await cancel.CancelAsync();
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(
                            () => db.Context.DataSource.OpenConnectionAsync(cancel.Token).AsTask());
                    }
                    break;
            }
        }

        Assert.Equal(0, held.Now);
        Assert.Equal(1, held.Peak);
        // Exactly one place: of two reads at once one waits for the other.
        await using var first = await db.Context.DataSource.OpenConnectionAsync().AsTask().Within();
        var second = AdmissionEngine.Read(db.Context);
        await Waits.StaysPending(second);
        await first.DisposeAsync();
        Assert.Equal(3, await second.Within());
    }
}
