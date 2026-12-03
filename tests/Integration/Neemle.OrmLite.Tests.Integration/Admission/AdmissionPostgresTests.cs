using System.Data.Common;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Integration.Exclusive;
using Neemle.OrmLite.Tests.Integration.Maintenance;
using Neemle.OrmLite.Tests.Integration.PoolOptions;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Admission;

// ORML-142 S16 on a real PostgreSQL (ORMLITE_TEST_POSTGRES): the default limit is the pool's Maximum Pool Size, so a pool
// of 2 with a 1 second connection timeout serves 20 reads that each hold for longer than that, in order, with no pool
// exhausted error (AC-142-06); the slot is returned on a unit of work and a stream (AC-142-04 on PostgreSQL); and two contexts
// built from one caller-supplied replica data source with a real pool share one limit (AC-142-10 a, ADR D12).
public sealed class AdmissionPostgresTests
{
    private static OrmLiteOptions Pool(string poolKeywords, Action<OrmLiteOptions>? set = null) =>
        PoolServer.Postgres(o =>
        {
            o.ConnectionString = poolKeywords;
            set?.Invoke(o);
        });

    private static async Task<long> OneRead(OrmContext context, Held held, TimeSpan hold)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        using var _ = held.Enter();
        await Task.Delay(hold);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    [PostgresFact(DisplayName = "AC-142-06 Maximum Pool Size=2 with Timeout=1: 20 concurrent reads that each hold for more than a second all complete, never more than 2 are active, and no pool exhausted error is raised")]
    public async Task The_default_is_the_pool_size_and_no_pool_exhausted_error_is_raised()
    {
        await using var context = await OrmLite.OpenAsync(Pool("Maximum Pool Size=2;Timeout=1"));
        var held = new Held();
        var hold = TimeSpan.FromMilliseconds(1100);

        var reads = Enumerable.Range(0, 20).Select(_ => AdmissionEngine.Flow(() => OneRead(context, held, hold))).ToArray();
        var results = await Task.WhenAll(reads).WaitAsync(TimeSpan.FromSeconds(120));

        Assert.All(results, r => Assert.Equal(1, r));
        Assert.Equal(2, held.Peak);
        Assert.Equal(0, held.Now);
    }

    [PostgresFact(DisplayName = "AC-142-06 a single read that nobody contends with behaves as before")]
    public async Task An_uncontended_read_behaves_as_before()
    {
        await using var context = await OrmLite.OpenAsync(Pool("Maximum Pool Size=2;Timeout=1"));

        Assert.Equal(1, await OneRead(context, new Held(), TimeSpan.Zero).WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [PostgresFact(DisplayName = "AC-142-04 on PostgreSQL: with one place on the Request lane a unit of work holds it until it ends and a real stream returns it however it ends")]
    public async Task A_unit_of_work_and_a_stream_return_the_slot()
    {
        await using var db = await ExclusiveDatabase.OpenAsync("postgres", o => o.Admission.Request.MaxActive = 1, defaultAdmission: true);
        using var request = DbLane.Enter(DbLaneKind.Request);

        var unit = await UnitOfWork.BeginAsync(db.Context).Within();
        var read = AdmissionEngine.Read(db.Context, lane: DbLaneKind.Request);
        await Waits.StaysPending(read);
        await unit.CommitAsync();
        await unit.DisposeAsync();
        Assert.Equal(3, await read.Within());

        var rolled = await UnitOfWork.BeginAsync(db.Context).Within();
        await rolled.Transaction.RollbackAsync();
        await rolled.DisposeAsync();
        await using (var stream = JoinAuthorOrm.Query(db.Context).OrderBy(x => x.Name).StreamAsync().GetAsyncEnumerator())
        {
            Assert.True(await stream.MoveNextAsync().AsTask().Within());
            var waiting = AdmissionEngine.Read(db.Context, lane: DbLaneKind.Request);
            await Waits.StaysPending(waiting);
            await stream.DisposeAsync();
            Assert.Equal(3, await waiting.Within());
        }
        Assert.Equal(3, await AdmissionEngine.Read(db.Context, lane: DbLaneKind.Request).Within());
    }

    [PostgresFact(DisplayName = "AC-142-10 a on PostgreSQL: two contexts built from one replica data source with a pool of 2 share one limit, 10 reads through each never hold more than 2 and none fails")]
    public async Task Two_contexts_on_one_replica_pool_share_one_limit()
    {
        var named = PoolServer.Postgres();
        var server = new NpgsqlConnectionStringBuilder
        {
            Host = named.Host, Port = named.Port ?? 5432, Username = named.Username, Password = named.Password,
            Database = named.Database ?? "postgres", MaxPoolSize = 2, Timeout = 1,
        };
        await using var replica = NpgsqlDataSource.Create(server.ConnectionString);
        var options = PoolServer.Postgres(o => o.ReplicaDataSource = replica);
        await using var one = await OrmLite.OpenAsync(options);
        await using var two = await OrmLite.OpenAsync(PoolServer.Postgres(o => o.ReplicaDataSource = replica));
        var held = new Held();
        var hold = TimeSpan.FromMilliseconds(300);

        var reads = Enumerable.Range(0, 10).SelectMany(_ => new[]
        {
            AdmissionEngine.Flow(() => OneRead(one.ForReads(), held, hold)),
            AdmissionEngine.Flow(() => OneRead(two.ForReads(), held, hold)),
        }).ToArray();
        var results = await Task.WhenAll(reads).WaitAsync(TimeSpan.FromSeconds(120));

        Assert.All(results, r => Assert.Equal(1, r));
        Assert.Equal(2, held.Peak);
    }
}
