using System.Data;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-131: ctx.ForReads() is a context over the configured replica for plain queries; everything that writes, locks
// or begins a unit of work is refused there before any connection opens, and the normal context stays the primary.
public sealed class ReplicaReadTests
{
    public ReplicaReadTests()
    {
        ProviderRegistry.Register(ReplicaFactory.Instance);
        ProviderRegistry.Register(NoReplicaFactory.Instance);
        UnitRow.Register();
    }

    private static Task<OrmContext> OpenAsync(DriverSource replica) =>
        OrmLite.OpenAsync(new OrmLiteOptions { Provider = ReplicaFactory.ProviderId, ReplicaDataSource = replica });

    [Fact(DisplayName = "a plain query of ForReads() runs on the replica data source and the normal context's on the primary")]
    public async Task Reads_go_to_the_replica()
    {
        var replica = new DriverSource("Host=replica");
        var primaryBefore = ReplicaFactory.Instance.Primary.Commands.Count;
        await using var context = await OpenAsync(replica);
        var reads = context.ForReads();

        Assert.Empty(await new Query<UnitRow>(reads, UnitRow.Map).Where(r => r.Name == "a").ToListAsync());
        var read = Assert.Single(replica.Log.Commands, c => c.Contains(UnitRow.Table, StringComparison.Ordinal));
        Assert.StartsWith("SELECT", read, StringComparison.Ordinal);
        Assert.DoesNotContain(ReplicaFactory.Instance.Primary.Commands.Skip(primaryBefore), c => c.Contains(UnitRow.Table, StringComparison.Ordinal));

        await new Query<UnitRow>(context, UnitRow.Map).ToListAsync();
        Assert.Contains(ReplicaFactory.Instance.Primary.Commands.Skip(primaryBefore), c => c.Contains(UnitRow.Table, StringComparison.Ordinal));
        Assert.Single(replica.Log.Commands, c => c.Contains(UnitRow.Table, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "ForReads() returns one replica context, and ForReads() of that context is itself")]
    public async Task ForReads_is_stable()
    {
        await using var context = await OpenAsync(new DriverSource("Host=replica"));

        Assert.Same(context.ForReads(), context.ForReads());
        Assert.Same(context.ForReads(), context.ForReads().ForReads());
        Assert.NotSame(context, context.ForReads());
    }

    [Fact(DisplayName = "ForReads() without a configured replica says how to configure one")]
    public async Task No_replica_no_reads_context()
    {
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = ReplicaFactory.ProviderId });

        var refusal = Assert.Throws<InvalidOperationException>(() => context.ForReads());
        Assert.Contains("ReplicaConnectionString", refusal.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => new OrmContext(new DriverSource("Host=x"), PostgresProvider.Instance).ForReads());
    }

    [Fact(DisplayName = "a replica opened from the connection string is owned and disposed with the context; a given data source is the caller's")]
    public async Task Replica_ownership()
    {
        var given = new DriverSource("Host=given");
        await (await OpenAsync(given)).DisposeAsync();
        Assert.Empty(await new Query<UnitRow>(new OrmContext(given, PostgresProvider.Instance), UnitRow.Map).ToListAsync());

        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = ReplicaFactory.ProviderId,
            ReplicaConnectionString = "Host=from-string",
        });
        Assert.Empty(await new Query<UnitRow>(context.ForReads(), UnitRow.Map).ToListAsync());
        Assert.Contains(ReplicaFactory.Instance.Created!.Log.Commands, c => c.Contains(UnitRow.Table, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "the context disposes the replica it opened from the connection string, never a given one")]
    public async Task Replica_from_the_connection_string_is_disposed_with_the_context()
    {
        var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = ReplicaFactory.ProviderId,
            ReplicaConnectionString = "Host=from-string",
        });
        var opened = ReplicaFactory.Instance.Created!;
        Assert.False(opened.Disposed);
        await context.DisposeAsync();
        Assert.True(opened.Disposed);

        var given = new DriverSource("Host=given");
        await (await OpenAsync(given)).DisposeAsync();
        Assert.False(given.Disposed);
    }

    [Fact(DisplayName = "setting both a replica connection string and a replica data source is refused")]
    public async Task Both_is_refused() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = ReplicaFactory.ProviderId,
            ReplicaConnectionString = "Host=a",
            ReplicaDataSource = new DriverSource("Host=b"),
        }));

    [Fact(DisplayName = "a provider that does not route reads refuses a configured replica and opens without one")]
    public async Task Default_factory_refuses_a_replica()
    {
        var byString = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(
            new OrmLiteOptions { Provider = NoReplicaFactory.ProviderId, ReplicaConnectionString = "Host=r" }));
        Assert.Contains("'" + NoReplicaFactory.ProviderId + "' does not route reads", byString.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(
            new OrmLiteOptions { Provider = NoReplicaFactory.ProviderId, ReplicaDataSource = new DriverSource("Host=r") }));
        await using var plain = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = NoReplicaFactory.ProviderId, ReplicaConnectionString = " " });
        Assert.Throws<InvalidOperationException>(() => plain.ForReads());
    }

    [Fact(DisplayName = "SQLite: configuring a replica is a configuration error at OrmLite.OpenAsync")]
    public async Task Sqlite_refuses_a_replica()
    {
        SqliteProviderFactory.Register();
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "sqlite",
            Path = Path.Combine(Path.GetTempPath(), "never-created-" + Guid.NewGuid().ToString("N") + ".db"),
            ReplicaConnectionString = "Data Source=replica.db",
        }));
        Assert.Contains("'sqlite' does not route reads to a replica", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PostgreSQL builds the replica from the connection string with the Pooling option, or takes the caller's data source")]
    public async Task Postgres_replica_data_source()
    {
        var factory = PostgresProviderFactory.Instance;
        var given = new DriverSource("Host=given");

        Assert.Same(given, factory.CreateReplicaDataSource(new OrmLiteOptions { ReplicaDataSource = given }));
        Assert.Null(factory.CreateReplicaDataSource(new OrmLiteOptions()));
        Assert.Null(factory.CreateReplicaDataSource(new OrmLiteOptions { ReplicaConnectionString = "  " }));
        await using var plain = factory.CreateReplicaDataSource(new OrmLiteOptions { ReplicaConnectionString = "Host=replica;Database=r" })!;
        Assert.Contains("Host=replica", plain.ConnectionString, StringComparison.Ordinal);
        Assert.DoesNotContain("Pooling", plain.ConnectionString, StringComparison.Ordinal);
        await using var unpooled = factory.CreateReplicaDataSource(new OrmLiteOptions { ReplicaConnectionString = "Host=replica", Pooling = false })!;
        Assert.Contains("Pooling=False", unpooled.ConnectionString, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the replica connection string binds from settings and from the environment")]
    public void Replica_setting_binds()
    {
        var bound = OrmLiteOptions.FromSettings([new("OrmLite:ReplicaConnectionString", "Host=replica")]);
        Assert.Equal("Host=replica", bound.ReplicaConnectionString);

        const string variable = "OrmLiteUnitReplica__ReplicaConnectionString";
        Environment.SetEnvironmentVariable(variable, "Host=env-replica");
        try
        {
            Assert.Equal("Host=env-replica", OrmLiteOptions.Load("OrmLiteUnitReplica").ReplicaConnectionString);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
        Assert.Null(OrmLiteOptions.Load("OrmLiteUnitReplica").ReplicaConnectionString);
    }

    [Fact(DisplayName = "writes, DDL, migrations, row locks and units of work through ForReads() are refused before any connection opens")]
    public async Task Writes_through_reads_are_refused_before_io()
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);
        var reads = context.ForReads();
        var connection = new DriverConnection(replica.Log);
        Query<UnitRow> Q() => new Query<UnitRow>(reads, UnitRow.Map).Where(r => r.Name == "a");

        var refusals = new List<Func<Task>>
        {
            () => UnitOfWork.BeginAsync(reads),
            () => UnitOfWork.BeginAsync(reads, IsolationLevel.Serializable),
            () => reads.MigrateAsync(),
            () => reads.MigrateAsync([]),
            () => OrmExec.InsertAsync(reads, null!, []),
            () => OrmExec.UpdateAsync(reads, null!, []),
            () => OrmExec.DeleteAsync(reads, null!, null),
            () => OrmExec.InsertAsync(reads, connection, null!, []),
            () => Q().Set(r => r.Name, "b").UpdateAsync(),
            () => Q().DeleteAsync(),
            () => Q().DeleteReturningAsync([r => r.Id]),
            () => new Query<UnitRow>(reads, UnitRow.Map).UpsertAsync(
                new Row<UnitRow>().With(r => r.Id, Guid.NewGuid()).With(r => r.Name, "u"), [r => r.Id], OnConflict.DoNothing),
            () => new Query<UnitRow>(reads, UnitRow.Map).InsertManyAsync(
                [new Row<UnitRow>().With(r => r.Id, Guid.NewGuid()).With(r => r.Name, "m")]),
            () => Task.FromResult(Q().ForUpdate()),
            () => Task.FromResult(Q().ForNoKeyUpdate()),
            () => GraphSave.SaveAsync<UnitRow>(reads, null!),
            () => OrphanCollections.BeginAsync<UnitRow, UnitRow, Guid, Guid>(reads, null!, Guid.Empty, null!),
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
        Assert.Equal(0, replica.Log.Opens);
        Assert.Empty(replica.Log.Commands);
    }

    [Fact(DisplayName = "the row-lock overloads that take a LockWait are refused through ForReads() before any connection opens")]
    public async Task Lock_wait_row_locks_are_refused_before_io()
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);
        var reads = context.ForReads();
        Query<UnitRow> Q() => new Query<UnitRow>(reads, UnitRow.Map).Where(r => r.Name == "a");

        foreach (var wait in new[] { LockWait.Wait, LockWait.NoWait, LockWait.SkipLocked })
        {
            var forUpdate = Assert.Throws<InvalidOperationException>(() => Q().ForUpdate(wait));
            Assert.Contains("ForReads()", forUpdate.Message, StringComparison.Ordinal);
            var forNoKeyUpdate = Assert.Throws<InvalidOperationException>(() => Q().ForNoKeyUpdate(wait));
            Assert.Contains("ForReads()", forNoKeyUpdate.Message, StringComparison.Ordinal);
        }
        Assert.Equal(0, replica.Log.Opens);
        Assert.Empty(replica.Log.Commands);
    }

    [Fact(DisplayName = "the primary context still writes, and the guards let a missing context through to their own refusal")]
    public async Task The_primary_still_writes()
    {
        await using var context = await OpenAsync(new DriverSource("Host=replica"));
        var before = ReplicaFactory.Instance.Primary.Commands.Count;

        await new Query<UnitRow>(context, UnitRow.Map).Where(r => r.Name == "a").DeleteAsync();
        await new Query<UnitRow>(context, UnitRow.Map).InsertManyAsync(
            [new Row<UnitRow>().With(r => r.Id, Guid.NewGuid()).With(r => r.Name, "m")]);
        await OrmExec.DeleteAsync(context, UnitRow.Descriptor(), Guid.NewGuid());
        var unregistered = await Assert.ThrowsAsync<InvalidOperationException>(() => context.MigrateAsync());
        Assert.DoesNotContain("ForReads()", unregistered.Message, StringComparison.Ordinal);
        await context.MigrateAsync([]);
        await using (var unit = await UnitOfWork.BeginAsync(context, IsolationLevel.Serializable))
            await unit.CommitAsync();

        Assert.Contains(ReplicaFactory.Instance.Primary.Commands.Skip(before), c => c.StartsWith("DELETE", StringComparison.Ordinal));
        await Assert.ThrowsAsync<GraphSaveException>(() => GraphSave.SaveAsync<UnitRow>(null!, null!));
        await Assert.ThrowsAsync<OrphanException>(() => OrphanCollections.BeginAsync<UnitRow, UnitRow, Guid, Guid>(null!, null!, Guid.Empty, null!));
        await Assert.ThrowsAsync<SchemaDiffException>(() => SchemaDiffFixtureRunner.RunAsync(null!, null!));
        var irreversible = MigrationContribution.Of("0001_unit", Reversibility.Irreversible, []);
        var notReverted = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RevertAsync(context.DataSource, context.Provider, irreversible));
        Assert.Contains("Irreversible", notReverted.Message, StringComparison.Ordinal);
    }
}
