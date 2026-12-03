using System.Collections.Concurrent;
using System.Data.Common;
using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Admission;

// ORML-142 S15 (AC-142-05): on a real SQLite file with no Admission setting there is one connection per database, shared
// by the Request and Background lanes and by every context on the file; 60 reads behind one lease run one at a time in
// arrival order; another file is not delayed; a lane's own limit replaces the default for that lane only.
public sealed class AdmissionSqliteDefaultTests
{
    private static Task<ExclusiveDatabase> Open(Action<OrmLiteOptions>? configure = null) =>
        ExclusiveDatabase.OpenAsync("sqlite", configure, defaultAdmission: true);

    // A read on the given lane that records when it was admitted. The open is called here, on the caller's thread, so the
    // call has reached the queue (or been admitted) when it returns: the arrival order is the call order, with no sleep.
    private static Task LaneRead(OrmContext context, DbLaneKind lane, int index, ConcurrentQueue<int> order, Held held)
    {
        ValueTask<DbConnection> open;
        using (DbLane.Enter(lane)) open = context.DataSource.OpenConnectionAsync();
        return CompleteAsync(open, index, order, held);
    }

    private static async Task CompleteAsync(ValueTask<DbConnection> open, int index, ConcurrentQueue<int> order, Held held)
    {
        await using var connection = await open;
        using var inside = held.Enter();
        order.Enqueue(index);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM it_join_authors";
        await command.ExecuteScalarAsync();
    }

    [Fact(DisplayName = "with one lease held, 50 Request and 10 Background reads queue, never more than one is active across both lanes, and all complete in arrival order")]
    public async Task Sixty_reads_run_one_at_a_time_in_arrival_order()
    {
        await using var db = await Open();
        var order = new ConcurrentQueue<int>();
        var held = new Held();
        var holder = await db.Context.DataSource.OpenConnectionAsync().AsTask().Within();

        var reads = new List<Task>();
        for (var i = 0; i < 60; i++)
        {
            // 10 Background reads arrive after 50 Request reads.
            reads.Add(LaneRead(db.Context, i < 50 ? DbLaneKind.Request : DbLaneKind.Background, i, order, held));
        }
        await Waits.StaysPending(reads[0]);
        Assert.Empty(order);

        await holder.DisposeAsync();
        await Task.WhenAll(reads).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(Enumerable.Range(0, 60), order.ToArray());
        Assert.Equal(1, held.Peak);
        Assert.Equal(0, held.Now);
    }

    [Fact(DisplayName = "two contexts over one file share the slot, and a context over another file is not delayed")]
    public async Task One_slot_per_file_for_every_context()
    {
        await using var db = await Open();
        await using var other = await Open();
        var second = await db.SecondAsync();
        var holder = await db.Context.DataSource.OpenConnectionAsync().AsTask().Within();

        var sameFile = AdmissionEngine.Read(second);
        var otherFile = AdmissionEngine.Read(other.Context);

        Assert.Equal(3, await otherFile.Within());
        await Waits.StaysPending(sameFile);
        await holder.DisposeAsync();
        Assert.Equal(3, await sameFile.Within());
    }

    [Fact(DisplayName = "a lane's own MaxActive replaces the default for that lane only")]
    public async Task An_explicit_limit_replaces_the_default_for_its_lane()
    {
        await using var db = await Open(o => o.Admission.Request.MaxActive = 3);
        using var request = DbLane.Enter(DbLaneKind.Request);
        var held = new List<System.Data.Common.DbConnection>();
        for (var i = 0; i < 3; i++) held.Add(await db.Context.DataSource.OpenConnectionAsync().AsTask().Within());
        var fourth = AdmissionEngine.Flow(async () =>
        {
            using var inner = DbLane.Enter(DbLaneKind.Request);
            return await Waits.ReadCountAsync(db.Context);
        });
        await Waits.StaysPending(fourth);

        // The Background lane keeps the database's one connection: it waits for no Request lease, and a second one waits for it.
        var background = AdmissionEngine.Flow(async () =>
        {
            using var inner = DbLane.Enter(DbLaneKind.Background);
            await using var only = await db.Context.DataSource.OpenConnectionAsync();
            await using var command = only.CreateCommand();
            command.CommandText = "SELECT count(*) FROM it_join_authors";
            return Convert.ToInt64(await command.ExecuteScalarAsync());
        });
        await held[0].DisposeAsync();
        Assert.Equal(3, await fourth.Within());
        Assert.Equal(3, await background.Within());
        foreach (var connection in held.Skip(1)) await connection.DisposeAsync();
    }
}
