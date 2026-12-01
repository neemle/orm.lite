using System.Data.Common;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;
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

        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key) => Note();

        public ValueTask AfterDeleteAsync(IReadOnlyList<object?> key) => Note();

        private ValueTask Note()
        {
            Calls++;
            return default;
        }
    }

    // Counts the delete hooks of a generated entity (Ticket, Doc).
    private sealed class DeleteHooks<T> : IEntitySubscriber<T> where T : class
    {
        public int Calls { get; private set; }

        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key)
        {
            Calls++;
            return default;
        }

        public ValueTask AfterDeleteAsync(IReadOnlyList<object?> key)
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

    // Two databases that hold the generated model (Ticket and Doc), each with one row of its own: the primary's carries
    // "on primary", the replica's "on replica"; the Doc has the same id and version in both.
    private static async Task<(string Primary, string Replica, long TicketId, Doc Doc)> GeneratedDatabasesAsync(PostgresServer server)
    {
        PostgresProviderFactory.Register();
        var id = Guid.NewGuid();
        var doc = new Doc { Id = id };
        long ticketId = 0;
        var databases = new List<string>();
        foreach (var role in new[] { "on primary", "on replica" })
        {
            var connectionString = await server.CreateDatabaseAsync();
            databases.Add(connectionString);
            await using var seed = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = connectionString });
            await seed.MigrateAsync();
            var ticket = new Ticket { Title = role };
            await TicketOrm.InsertAsync(seed, ticket);
            ticketId = ticket.Id;
            doc = new Doc { Id = id, Title = role };
            await DocOrm.InsertAsync(seed, doc);
        }
        return (databases[0], databases[1], ticketId, doc);
    }

    private static Task<int> GeneratedDelete(string entity, OrmContext db, DbConnection? connection, long ticketId, Doc doc) =>
        (entity, connection) switch
        {
            ("ticket", null) => TicketOrm.DeleteAsync(db, ticketId),
            ("ticket", _) => TicketOrm.DeleteAsync(db, connection, ticketId),
            ("doc", null) => DocOrm.DeleteAsync(db, doc.Id, doc.Version),
            ("doc", _) => DocOrm.DeleteAsync(db, connection, doc.Id, doc.Version),
            _ => throw new ArgumentOutOfRangeException(nameof(entity), entity, "unknown generated entity"),
        };

    private static async Task AssertTitlesAsync(OrmContext context, string[] tickets, string[] docs)
    {
        Assert.Equal(tickets, (await TicketOrm.Query(context).ToListAsync()).Select(t => t.Title).ToArray());
        Assert.Equal(docs, (await DocOrm.Query(context).ToListAsync()).Select(d => d.Title).ToArray());
    }

    [SkippableTheory(DisplayName = "a generated delete through ForReads() is refused before its delete hooks run and before a connection opens, scalar key and versioned, owned or on a given connection")]
    [InlineData("ticket", false)]
    [InlineData("ticket", true)]
    [InlineData("doc", false)]
    [InlineData("doc", true)]
    public async Task Generated_deletes_through_reads_are_refused_before_the_hooks(string entity, bool borrowed)
    {
        await using var server = PostgresServer.Require();
        var (primary, replica, ticketId, doc) = await GeneratedDatabasesAsync(server);
        await using var counting = new OpenCountingSource(NpgsqlDataSource.Create(replica));
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaDataSource = counting,
        });
        var reads = context.ForReads();
        var tickets = new DeleteHooks<Ticket>();
        var docs = new DeleteHooks<Doc>();
        reads.Subscribe(tickets).Subscribe(docs);
        await using var primaryConnection = await context.DataSource.OpenConnectionAsync();

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => GeneratedDelete(entity, reads, borrowed ? primaryConnection : null, ticketId, doc));

        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, tickets.Calls);
        Assert.Equal(0, docs.Calls);
        Assert.Equal(0, counting.Opens);
        await AssertTitlesAsync(reads, ["on replica"], ["on replica"]);
        await AssertTitlesAsync(context, ["on primary"], ["on primary"]);
    }

    [SkippableTheory(DisplayName = "the normal context runs a generated delete on the primary database with its delete hooks and leaves the replica database as it was")]
    [InlineData("ticket")]
    [InlineData("doc")]
    public async Task The_primary_runs_generated_deletes_with_their_hooks(string entity)
    {
        await using var server = PostgresServer.Require();
        var (primary, replica, ticketId, doc) = await GeneratedDatabasesAsync(server);
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaConnectionString = replica, Pooling = false,
        });
        var tickets = new DeleteHooks<Ticket>();
        var docs = new DeleteHooks<Doc>();
        context.Subscribe(tickets).Subscribe(docs);

        var rows = await GeneratedDelete(entity, context, null, ticketId, doc);

        Assert.Equal(1, rows);
        Assert.Equal(entity == "ticket" ? 2 : 0, tickets.Calls);
        Assert.Equal(entity == "doc" ? 2 : 0, docs.Calls);
        await AssertTitlesAsync(
            context, entity == "ticket" ? [] : ["on primary"], entity == "doc" ? [] : ["on primary"]);
        await AssertTitlesAsync(context.ForReads(), ["on replica"], ["on replica"]);
    }
}
