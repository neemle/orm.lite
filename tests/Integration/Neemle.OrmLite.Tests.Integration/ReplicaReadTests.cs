using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Npgsql;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed record ReplicaItem(Guid Id, string Name)
{
    public const string Table = "replica_items";

    public static void Register() => OrmMeta.Register<ReplicaItem>(Table, Column, ["id", "name"]);

    public static ReplicaItem Map(DbDataReader reader) => new(reader.GetGuid(0), reader.GetString(1));

    private static string Column(string member) => member switch
    {
        nameof(Id) => "id",
        nameof(Name) => "name",
        _ => throw new ArgumentOutOfRangeException(nameof(member), member, "unknown member"),
    };
}

// ORML-131 on a real PostgreSQL with two databases standing in for the primary and the replica: a plain query of
// ctx.ForReads() reads the replica database, the normal context reads and writes the primary, everything that writes
// or locks through ForReads() is refused before any connection, and an unavailable replica fails the read with the
// driver's own error.
public sealed class PostgresReplicaReadTests
{
    private const string Create = "CREATE TABLE replica_items (id uuid PRIMARY KEY, name text NOT NULL)";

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

    [SkippableFact(DisplayName = "ForReads() reads the replica database from the replica connection string; the normal context reads the primary")]
    public async Task Reads_go_to_the_replica_database()
    {
        await using var server = PostgresServer.Require();
        var (primary, replica) = await TwoDatabasesAsync(server);
        ReplicaItem.Register();
        PostgresProviderFactory.Register();
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaConnectionString = replica, Pooling = false,
        });

        Assert.Equal(["on replica"], await NamesAsync(context.ForReads()));
        Assert.Equal(["on primary"], await NamesAsync(context));
        Assert.Same(context.ForReads(), context.ForReads().ForReads());
        await using var connection = await context.ForReads().DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT current_database()";
        Assert.Equal(new NpgsqlConnectionStringBuilder(replica).Database, await command.ExecuteScalarAsync());
    }

    [SkippableFact(DisplayName = "a write through the normal context is read back there at once (read-after-write) and is not on the replica")]
    public async Task The_normal_context_is_the_read_after_write_path()
    {
        await using var server = PostgresServer.Require();
        var (primary, replica) = await TwoDatabasesAsync(server);
        ReplicaItem.Register();
        PostgresProviderFactory.Register();
        await using var context = await OrmLite.OpenAsync(OrmLiteOptions.FromSettings(
        [
            new("OrmLite:Provider", "postgres"), new("OrmLite:ConnectionString", primary),
            new("OrmLite:ReplicaConnectionString", replica),
        ]));

        await using (var unit = await UnitOfWork.BeginAsync(context))
        {
            await new Query<ReplicaItem>(context, ReplicaItem.Map).On(unit)
                .InsertManyAsync([new Row<ReplicaItem>().With(i => i.Id, Guid.NewGuid()).With(i => i.Name, "written")]);
            await unit.CommitAsync();
        }

        Assert.Equal(["on primary", "written"], (await NamesAsync(context)).Order(StringComparer.Ordinal));
        Assert.Equal(["on replica"], await NamesAsync(context.ForReads()));
    }

    [SkippableFact(DisplayName = "a caller's replica data source is used as it is and stays the caller's after the context is disposed")]
    public async Task A_given_replica_data_source()
    {
        await using var server = PostgresServer.Require();
        var (primary, replica) = await TwoDatabasesAsync(server);
        ReplicaItem.Register();
        PostgresProviderFactory.Register();
        await using var given = NpgsqlDataSource.Create(replica);

        await using (var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaDataSource = given,
        }))
            Assert.Equal(["on replica"], await NamesAsync(context.ForReads()));

        await using var still = await given.OpenConnectionAsync();
        Assert.Equal(ConnectionState.Open, still.State);
    }

    [SkippableFact(DisplayName = "the replica connection string also binds from the environment")]
    public async Task Replica_from_the_environment()
    {
        await using var server = PostgresServer.Require();
        var (primary, replica) = await TwoDatabasesAsync(server);
        ReplicaItem.Register();
        PostgresProviderFactory.Register();
        const string section = "OrmLiteItReplica";
        string[] names = ["Provider", "ConnectionString", "ReplicaConnectionString"];
        Environment.SetEnvironmentVariable(section + "__Provider", "postgres");
        Environment.SetEnvironmentVariable(section + "__ConnectionString", primary);
        Environment.SetEnvironmentVariable(section + "__ReplicaConnectionString", replica);
        try
        {
            await using var context = await OrmLite.OpenAsync(OrmLiteOptions.Load(section));
            Assert.Equal(["on replica"], await NamesAsync(context.ForReads()));
        }
        finally
        {
            foreach (var name in names) Environment.SetEnvironmentVariable(section + "__" + name, null);
        }
        Assert.Null(OrmLiteOptions.Load(section).ReplicaConnectionString);
    }

    [SkippableFact(DisplayName = "an unavailable replica fails the read with the driver's error, with no fallback to the primary")]
    public async Task An_unavailable_replica_is_not_replaced()
    {
        await using var server = PostgresServer.Require();
        var (primary, _) = await TwoDatabasesAsync(server);
        ReplicaItem.Register();
        PostgresProviderFactory.Register();
        var nowhere = new NpgsqlConnectionStringBuilder(primary) { Database = "ormlite_it_missing_" + Guid.NewGuid().ToString("N") }.ConnectionString;
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaConnectionString = nowhere,
        });

        await Assert.ThrowsAsync<PostgresException>(() => NamesAsync(context.ForReads()));
        Assert.Equal(["on primary"], await NamesAsync(context));
    }

    [SkippableFact(DisplayName = "writes, DDL, migrations, row locks and units of work through ForReads() are refused before any connection opens")]
    public async Task Writes_through_reads_are_refused()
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
        await using var primaryConnection = await context.DataSource.OpenConnectionAsync();
        Query<ReplicaItem> Q() => new Query<ReplicaItem>(reads, ReplicaItem.Map).Where(i => i.Name == "on replica");
        var row = new Row<ReplicaItem>().With(i => i.Id, Guid.NewGuid()).With(i => i.Name, "x");

        var refusals = new List<Func<Task>>
        {
            () => UnitOfWork.BeginAsync(reads),
            () => UnitOfWork.BeginAsync(reads, IsolationLevel.Serializable),
            () => reads.MigrateAsync(),
            () => reads.MigrateAsync([]),
            () => OrmExec.InsertAsync(reads, null!, []),
            () => OrmExec.UpdateAsync(reads, null!, []),
            () => OrmExec.DeleteAsync(reads, null!, null),
            () => OrmExec.UpdateAsync(reads, primaryConnection, null!, []),
            () => Q().Set(i => i.Name, "y").UpdateAsync(),
            () => Q().DeleteAsync(),
            () => Q().On(primaryConnection).DeleteReturningAsync([i => i.Id]),
            () => new Query<ReplicaItem>(reads, ReplicaItem.Map).UpsertAsync(row, [i => i.Id], OnConflict.DoNothing),
            () => new Query<ReplicaItem>(reads, ReplicaItem.Map).InsertManyAsync([row]),
            () => Task.FromResult(Q().ForUpdate()),
            () => Task.FromResult(Q().ForNoKeyUpdate()),
            () => GraphSave.SaveAsync<ReplicaItem>(reads, null!),
            () => OrphanCollections.BeginAsync<ReplicaItem, ReplicaItem, Guid, Guid>(reads, null!, Guid.Empty, null!),
            () => SchemaDiffFixtureRunner.RunAsync(reads, null!),
            () => MigrationRunner.RunAsync(reads.DataSource, reads.Provider, []),
            () => MigrationRunner.ApplyAsync(reads.DataSource, reads.Provider, []),
            () => MigrationRunner.RevertAsync(reads.DataSource, reads.Provider, default),
        };

        foreach (var refused in refusals)
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(refused);
            Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
        }
        Assert.Equal(0, counting.Opens);
        Assert.Equal(["on replica"], await NamesAsync(reads));
        Assert.Equal(1, counting.Opens);
        await Assert.ThrowsAsync<GraphSaveException>(() => GraphSave.SaveAsync<ReplicaItem>(null!, null!));
        await Assert.ThrowsAsync<OrphanException>(() => OrphanCollections.BeginAsync<ReplicaItem, ReplicaItem, Guid, Guid>(null!, null!, Guid.Empty, null!));
        await Assert.ThrowsAsync<SchemaDiffException>(() => SchemaDiffFixtureRunner.RunAsync(null!, null!));
        var irreversible = MigrationContribution.Of("0001_it", Reversibility.Irreversible, []);
        var notReverted = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RevertAsync(context.DataSource, context.Provider, irreversible));
        Assert.Contains("Irreversible", notReverted.Message, StringComparison.Ordinal);
        var descriptor = EntityDescriptor.Of(nameof(ReplicaItem), ReplicaItem.Table, false)
            .Property(nameof(ReplicaItem.Id), "id", ColumnType.Uuid, false, true)
            .Property(nameof(ReplicaItem.Name), "name", ColumnType.Text, false, false);
        Assert.Equal(0, await OrmExec.DeleteAsync(context, descriptor, Guid.NewGuid()));
        var unregistered = await Assert.ThrowsAsync<InvalidOperationException>(() => context.MigrateAsync());
        Assert.DoesNotContain("ForReads()", unregistered.Message, StringComparison.Ordinal);
        await context.MigrateAsync([]);
    }

    [SkippableFact(DisplayName = "the row-lock overloads that take a LockWait are refused through ForReads() before any connection opens")]
    public async Task Lock_wait_row_locks_are_refused()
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
        Query<ReplicaItem> Q() => new Query<ReplicaItem>(reads, ReplicaItem.Map).Where(i => i.Name == "on replica");

        foreach (var wait in new[] { LockWait.Wait, LockWait.NoWait, LockWait.SkipLocked })
        {
            var forUpdate = Assert.Throws<InvalidOperationException>(() => Q().ForUpdate(wait));
            Assert.Contains("ForReads()", forUpdate.Message, StringComparison.Ordinal);
            var forNoKeyUpdate = Assert.Throws<InvalidOperationException>(() => Q().ForNoKeyUpdate(wait));
            Assert.Contains("ForReads()", forNoKeyUpdate.Message, StringComparison.Ordinal);
        }
        Assert.Equal(0, counting.Opens);
    }

    [SkippableFact(DisplayName = "ForReads() without a replica, and a replica configured twice, are refused")]
    public async Task Configuration_refusals()
    {
        await using var server = PostgresServer.Require();
        var (primary, replica) = await TwoDatabasesAsync(server);
        PostgresProviderFactory.Register();
        await using var given = NpgsqlDataSource.Create(replica);

        await using (var plain = await OrmLite.OpenAsync(OrmLiteOptions.FromConnectionString("postgres", primary)))
            Assert.Throws<InvalidOperationException>(() => plain.ForReads());
        await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaConnectionString = replica, ReplicaDataSource = given,
        }));
        await using var blank = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = primary, ReplicaConnectionString = " ",
        });
        Assert.Throws<InvalidOperationException>(() => blank.ForReads());
    }
}

// ORML-131 on SQLite: a replica is a configuration error, whether given as a connection string or a data source.
[Collection(SqlitePoolCollection.Name)]
public sealed class SqliteReplicaReadTests : IDisposable
{
    private readonly SqliteFiles _files = new();

    [Fact(DisplayName = "SQLite refuses a configured replica at OrmLite.OpenAsync")]
    public async Task Sqlite_refuses_a_replica()
    {
        SqliteProviderFactory.Register();
        var path = _files.Path("primary.db");

        var byString = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(
            new OrmLiteOptions { Provider = "sqlite", Path = path, ReplicaConnectionString = "Data Source=" + _files.Path("r.db") }));
        Assert.Contains("'sqlite' does not route reads to a replica", byString.Message, StringComparison.Ordinal);
        await using var given = new SqliteConnectionFactorySource("Data Source=" + _files.Path("r.db"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(
            new OrmLiteOptions { Provider = "sqlite", Path = path, ReplicaDataSource = given }));
        await using var plain = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = path });
        Assert.Throws<InvalidOperationException>(() => plain.ForReads());
    }

    public void Dispose() => _files.Dispose();
}

// A replica data source that counts the connections it opens: zero after a refused write means no I/O reached it.
internal sealed class OpenCountingSource(DbDataSource inner) : DbDataSource
{
    public int Opens { get; private set; }

    public override string ConnectionString => inner.ConnectionString;

    protected override DbConnection CreateDbConnection()
    {
        var connection = inner.CreateConnection();
        connection.StateChange += (_, change) =>
        {
            if (change.CurrentState == ConnectionState.Open) Opens++;
        };
        return connection;
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        await inner.DisposeAsync();
        await base.DisposeAsyncCore();
    }
}

// A plain SQLite data source (the provider builds its own); used only to offer SQLite a replica it must refuse.
internal sealed class SqliteConnectionFactorySource(string connectionString) : DbDataSource
{
    public override string ConnectionString => connectionString;

    protected override DbConnection CreateDbConnection() => new SqliteConnection(connectionString);
}
