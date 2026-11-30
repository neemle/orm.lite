using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Npgsql;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-131 AC-131-02 on a real PostgreSQL, the generated-entity forms: OrmExec.InsertEntityAsync/UpdateEntityAsync/
// DeleteEntityAsync, with and without a caller's connection, are refused through ForReads() before the entity hooks, the
// write gate and any connection; the advisory session lock and the maintenance surface of the replica context likewise.
// The replica database is untouched and the normal context writes the primary.
public sealed class PostgresReplicaEntityWriteTests
{
    private const string Create = "CREATE TABLE replica_items (id uuid PRIMARY KEY, name text NOT NULL)";

    private sealed class Hooks : IEntitySubscriber<ReplicaItem>
    {
        public int Calls { get; private set; }

        public ValueTask BeforeInsertAsync(ReplicaItem entity) => Note();

        public ValueTask AfterInsertAsync(ReplicaItem entity) => Note();

        public ValueTask BeforeUpdateAsync(ReplicaItem entity) => Note();

        public ValueTask AfterUpdateAsync(ReplicaItem entity) => Note();

        private ValueTask Note()
        {
            Calls++;
            return default;
        }
    }

    private static EntityDescriptor Descriptor() => EntityDescriptor.Of(nameof(ReplicaItem), ReplicaItem.Table, false)
        .Property(nameof(ReplicaItem.Id), "id", ColumnType.Uuid, false, true)
        .Property(nameof(ReplicaItem.Name), "name", ColumnType.Text, false, false);

    private static object?[] Values(ReplicaItem item) => [item.Id, item.Name];

    private static async Task<(string Primary, string Replica)> TwoDatabasesAsync(PostgresServer server)
    {
        var primary = await server.CreateDatabaseAsync();
        var replica = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(primary, Create);
        await PostgresServer.ExecAsync(replica, Create);
        await PostgresServer.ExecAsync(primary, "INSERT INTO replica_items VALUES (gen_random_uuid(), 'on primary')");
        await PostgresServer.ExecAsync(replica, "INSERT INTO replica_items VALUES (gen_random_uuid(), 'on replica')");
        return (primary, replica);
    }

    private static async Task<List<string>> NamesAsync(OrmContext context) =>
        (await new Query<ReplicaItem>(context, ReplicaItem.Map).ToListAsync()).Select(i => i.Name).ToList();

    private static Task Write(string write, OrmContext db, DbConnection? connection, ReplicaItem item)
    {
        var d = Descriptor();
        return (write, connection) switch
        {
            ("insert", null) => OrmExec.InsertEntityAsync(db, d, item, Values),
            ("insert", _) => OrmExec.InsertEntityAsync(db, connection, d, item, Values),
            ("update", null) => OrmExec.UpdateEntityAsync(db, d, item, Values),
            ("update", _) => OrmExec.UpdateEntityAsync(db, connection, d, item, Values),
            ("delete", null) => OrmExec.DeleteEntityAsync(db, d, [item.Id]),
            ("delete", _) => OrmExec.DeleteEntityAsync(db, connection, d, [item.Id]),
            _ => throw new ArgumentOutOfRangeException(nameof(write), write, "unknown entity write"),
        };
    }

    [SkippableTheory(DisplayName = "an entity insert, update or delete through ForReads() is refused with no hook and no connection opened, owned or on a given connection")]
    [InlineData("insert", false)]
    [InlineData("insert", true)]
    [InlineData("update", false)]
    [InlineData("update", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    public async Task Entity_writes_through_reads_are_refused(string write, bool borrowed)
    {
        await using var server = PostgresServer.Require();
        var (primary, replica) = await TwoDatabasesAsync(server);
        ReplicaItem.Register();
        PostgresProviderFactory.Register();
        await using var counting = new OpenCountingSource(NpgsqlDataSource.Create(replica));
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaDataSource = counting,
        });
        var reads = context.ForReads();
        var hooks = new Hooks();
        reads.Subscribe(hooks);
        await using var primaryConnection = await context.DataSource.OpenConnectionAsync();

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Write(write, reads, borrowed ? primaryConnection : null, new ReplicaItem(Guid.NewGuid(), "x")));

        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, hooks.Calls);
        Assert.Equal(0, counting.Opens);
        Assert.Equal(["on replica"], await NamesAsync(reads));
        Assert.Equal(["on primary"], await NamesAsync(context));
    }

    [SkippableFact(DisplayName = "the normal context writes an entity to the primary database and leaves the replica database as it was")]
    public async Task The_primary_writes_entities()
    {
        await using var server = PostgresServer.Require();
        var (primary, replica) = await TwoDatabasesAsync(server);
        ReplicaItem.Register();
        PostgresProviderFactory.Register();
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaConnectionString = replica, Pooling = false,
        });
        var hooks = new Hooks();
        context.Subscribe(hooks);
        var item = new ReplicaItem(Guid.NewGuid(), "written");

        await Write("insert", context, null, item);
        Assert.Equal(["on primary", "written"], (await NamesAsync(context)).Order(StringComparer.Ordinal));
        await Write("update", context, null, item with { Name = "changed" });
        Assert.Equal(["changed", "on primary"], (await NamesAsync(context)).Order(StringComparer.Ordinal));
        await Write("delete", context, null, item);

        Assert.Equal(["on primary"], await NamesAsync(context));
        Assert.Equal(["on replica"], await NamesAsync(context.ForReads()));
        Assert.Equal(4, hooks.Calls);
    }

    [SkippableFact(DisplayName = "an advisory session lock on the replica data source and the maintenance surface of ForReads() are refused with no connection opened")]
    public async Task Advisory_lock_and_maintenance_through_reads_are_refused()
    {
        await using var server = PostgresServer.Require();
        var (primary, replica) = await TwoDatabasesAsync(server);
        ReplicaItem.Register();
        PostgresProviderFactory.Register();
        await using var counting = new OpenCountingSource(NpgsqlDataSource.Create(replica));
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaDataSource = counting,
        });
        var reads = context.ForReads();

        var lockRefusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AdvisorySessionLocks.TryLeaseAsync(reads.Provider, reads.DataSource, 131, default));
        var maintenanceRefusal = Assert.Throws<InvalidOperationException>(() => reads.Maintenance);

        Assert.Contains("ForReads()", lockRefusal.Message, StringComparison.Ordinal);
        Assert.Contains("ForReads()", maintenanceRefusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, counting.Opens);
        await using var lease = await AdvisorySessionLocks.TryLeaseAsync(context.Provider, context.DataSource, 131, default);
        Assert.NotNull(lease);
        Assert.NotNull(context.Maintenance);
    }
}
