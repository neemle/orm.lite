using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// F1 (ORML-141 QA, round 1): once the cross-process enter command has been sent the lock is uncertain, whatever the command
// later answers or throws (a cancelled wait can still be granted by the server), so every way the acquisition fails after
// that sends the exit command, then ends the connection, with the original exception kept and nothing hung.
public sealed class ExclusiveUncertainEnterTests
{
    private const string Enter = "ENTER";
    private const string Exit = "EXIT";

    private static GateRig Rig(bool exclusive = false) => GateRig.Of(enter: Enter, exit: Exit, exclusive: exclusive);

    private static async Task AssertReleasedAsync(GateRig rig)
    {
        var open = rig.DataSource.OpenConnectionAsync();
        Assert.True(open.IsCompleted, "the gate is still raised");
        await (await open).DisposeAsync();
        var next = rig.Maintenance.AcquireExclusiveAsync();
        Assert.True(next.IsCompleted, "the next acquisition was not granted at once");
        await (await next).DisposeAsync();
    }

    private static void AssertExitThenDispose(GateRig rig)
    {
        Assert.Equal(1, rig.Log.Count("execute:" + Exit));
        Assert.True(rig.Log.IndexOf("execute:" + Exit) < rig.Log.IndexOf("dispose-connection:ops"));
        Assert.True(rig.Log.IndexOf("execute:" + Enter) < rig.Log.IndexOf("execute:" + Exit));
    }

    [Fact(DisplayName = "an enter command that fails after it was sent still gets its exit, then the connection ends, the gate " +
        "is down and the failure is the same instance")]
    public async Task Enter_failure_sends_the_exit()
    {
        var rig = Rig();
        var failure = new GateDbException("enter");
        rig.Ops.OnExecute = (text, _) => text == Enter ? Task.FromException(failure) : Task.CompletedTask;

        var thrown = await Assert.ThrowsAsync<GateDbException>(() => rig.Maintenance.AcquireExclusiveAsync().Within());

        Assert.Same(failure, thrown);
        AssertExitThenDispose(rig);
        rig.Ops.OnExecute = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "an enter command cancelled by the caller after it was sent still gets its exit, and the call throws" +
        " OperationCanceledException")]
    public async Task Enter_cancellation_sends_the_exit()
    {
        var rig = Rig();
        using var caller = new CancellationTokenSource();
        rig.Ops.OnExecute = (text, ct) => text == Enter ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask;
        var acquiring = rig.Maintenance.AcquireExclusiveAsync(ct: caller.Token);
        await Wait.StaysPending(acquiring);

        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquiring.Within());
        AssertExitThenDispose(rig);
        rig.Ops.OnExecute = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "an enter command still waiting when the Timeout passes gets its exit, and the call throws" +
        " TimeoutException")]
    public async Task Enter_timeout_sends_the_exit()
    {
        var rig = Rig();
        rig.Ops.OnExecute = (text, ct) => text == Enter ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask;

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => rig.Maintenance
            .AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(100) }).Within());

        Assert.Null(thrown.InnerException);
        AssertExitThenDispose(rig);
        rig.Ops.OnExecute = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "an exit command that fails on the failure path does not replace the original exception, and the " +
        "connection is still disposed")]
    public async Task Failing_exit_keeps_the_original()
    {
        var rig = Rig();
        var failure = new GateDbException("enter");
        rig.Ops.OnExecute = (text, _) => text switch
        {
            Enter => Task.FromException(failure),
            Exit => Task.FromException(new InvalidCastException("exit")),
            _ => Task.CompletedTask,
        };

        var thrown = await Assert.ThrowsAsync<GateDbException>(() => rig.Maintenance.AcquireExclusiveAsync().Within());

        Assert.Same(failure, thrown);
        AssertExitThenDispose(rig);
        rig.Ops.OnExecute = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "a failing connection disposal on the failure path does not replace the original exception either")]
    public async Task Failing_disposal_keeps_the_original()
    {
        var rig = Rig();
        var failure = new GateDbException("enter");
        rig.Ops.OnExecute = (text, _) => text == Enter ? Task.FromException(failure) : Task.CompletedTask;
        rig.Ops.DisposeFailure = new IOException("dispose");

        var thrown = await Assert.ThrowsAsync<GateDbException>(() => rig.Maintenance.AcquireExclusiveAsync().Within());

        Assert.Same(failure, thrown);
        rig.Ops.DisposeFailure = null;
        rig.Ops.OnExecute = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "a hung exit command is cut after the Timeout (5 seconds when there is none): the failed acquisition " +
        "ends with the original exception and a free slot, not with the hang")]
    public async Task Hung_exit_is_cut()
    {
        var rig = Rig();
        var failure = new GateDbException("enter");
        rig.Ops.OnExecute = (text, ct) => text switch
        {
            Enter => Task.FromException(failure),
            Exit => Task.Delay(Timeout.Infinite, ct),
            _ => Task.CompletedTask,
        };

        var acquiring = rig.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(150) });

        var thrown = await Assert.ThrowsAsync<GateDbException>(() => acquiring.Within());

        Assert.Same(failure, thrown);
        Assert.Contains("execute:" + Exit, rig.Log.Entries);
        rig.Ops.OnExecute = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "the exit command of the failure path runs under a token of its own: a cancelled caller does not cancel it")]
    public async Task Exit_does_not_use_the_acquisition_token()
    {
        var rig = Rig();
        using var caller = new CancellationTokenSource();
        var exitToken = default(CancellationToken);
        rig.Ops.OnExecute = (text, ct) =>
        {
            if (text == Exit) exitToken = ct;
            return text == Enter ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask;
        };
        var acquiring = rig.Maintenance.AcquireExclusiveAsync(ct: caller.Token);
        await Wait.StaysPending(acquiring);

        await caller.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquiring.Within());

        Assert.True(exitToken.CanBeCanceled);
        Assert.False(exitToken.IsCancellationRequested);
    }

    [Fact(DisplayName = "the scope's connection comes from the exclusive data source when the factory supplies one: nothing is " +
        "opened on the Ops lane, and disposing the scope disposes that connection")]
    public async Task Scope_uses_the_exclusive_source()
    {
        var rig = Rig(exclusive: true);

        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();

        Assert.Equal(1, rig.Exclusive!.Opens);
        Assert.Equal(0, rig.Ops.Opens);
        Assert.Contains("execute:" + Enter, rig.Log.Entries);
        await scope.DisposeAsync();
        Assert.Contains("dispose-connection:exclusive", rig.Log.Entries);
        Assert.Contains(rig.Exclusive.Commands, c => c.CommandText == Exit);
        Assert.Equal(0, rig.Ops.Opens);
    }

    [Fact(DisplayName = "a failed acquisition on the exclusive source ends that session: exit, then the exclusive connection is disposed")]
    public async Task Failed_acquisition_ends_the_exclusive_session()
    {
        var rig = Rig(exclusive: true);
        rig.Exclusive!.OnExecute = (text, _) => text == Enter ? Task.FromException(new GateDbException("enter")) : Task.CompletedTask;

        await Assert.ThrowsAsync<GateDbException>(() => rig.Maintenance.AcquireExclusiveAsync().Within());

        Assert.True(rig.Log.IndexOf("execute:" + Exit) < rig.Log.IndexOf("dispose-connection:exclusive"));
        Assert.Equal(0, rig.Ops.Opens);
    }

    [Fact(DisplayName = "without an exclusive data source the scope's connection is the Ops lane's, as before")]
    public async Task Scope_falls_back_to_the_ops_lane()
    {
        var rig = Rig();

        await using (await rig.Maintenance.AcquireExclusiveAsync().Within())
            Assert.Equal(1, rig.Ops.Opens);
    }

    [Fact(DisplayName = "IProviderFactory.CreateExclusiveDataSource is null by default, so a provider that does not override it keeps the Ops lane")]
    public void Factory_default_is_null()
    {
        IProviderFactory factory = ReplicaFactory.Instance;

        Assert.Null(factory.CreateExclusiveDataSource(new OrmLiteOptions()));
        IProviderFactory sqlite = Sqlite.SqliteProviderFactory.Instance;
        Assert.Null(sqlite.CreateExclusiveDataSource(new OrmLiteOptions()));
    }

    private static string? Setting(string connectionString, string key) =>
        new DbConnectionStringBuilder { ConnectionString = connectionString }.TryGetValue(key, out var value)
            ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : null;

    [Fact(DisplayName = "the PostgreSQL factory's exclusive data source is the lane's connection string with Pooling off and the " +
        "pool options left out (the lane stays pooled); nothing connects")]
    public async Task Postgres_exclusive_source_is_unpooled()
    {
        var options = new OrmLiteOptions
        {
            Host = "db.invalid", Port = 5499, Database = "app", Username = "u", Password = "a-test-password", MaxPoolSize = 7,
        };

        await using var source = PostgresProviderFactory.Instance.CreateExclusiveDataSource(options)!;
        await using var lane = PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Ops);

        Assert.Equal("False", Setting(source.ConnectionString, "Pooling"), ignoreCase: true);
        Assert.Equal("db.invalid", Setting(source.ConnectionString, "Host"));
        Assert.Equal("5499", Setting(source.ConnectionString, "Port"));
        Assert.Equal("app", Setting(source.ConnectionString, "Database"));
        Assert.False(string.Equals("False", Setting(lane.ConnectionString, "Pooling"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal("7", Setting(lane.ConnectionString, "Maximum Pool Size"));
        Assert.NotSame(lane, source);
    }

    [Fact(DisplayName = "a connection string that sets Multiplexing does not make the exclusive source fail with the driver's own refusal: " +
        "the source is unpooled with Multiplexing off, and the lane's string keeps Multiplexing for the library's named refusal (ORML-438)")]
    public async Task Postgres_exclusive_source_drops_multiplexing()
    {
        var options = new OrmLiteOptions
        {
            ConnectionString = "Host=db.invalid;Port=5499;Database=app;Username=u;Password=a-test-password;Multiplexing=true",
        };

        await using var source = PostgresProviderFactory.Instance.CreateExclusiveDataSource(options)!;
        await using var lane = PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Ops);

        Assert.Equal("False", Setting(source.ConnectionString, "Pooling"), ignoreCase: true);
        Assert.True(Setting(source.ConnectionString, "Multiplexing") is null
            || string.Equals("False", Setting(source.ConnectionString, "Multiplexing"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal("True", Setting(lane.ConnectionString, "Multiplexing"), ignoreCase: true);
        var refusal = Assert.Throws<InvalidOperationException>(() => PostgresProvider.Instance.ValidateDataSource("Ops", lane));
        Assert.Contains("Multiplexing", refusal.Message, StringComparison.Ordinal);
        PostgresProvider.Instance.ValidateDataSource("ExclusiveSource", source);
    }

    [Fact(DisplayName = "the exclusive data source is validated like a lane: one the provider refuses (No Reset On Close) refuses the context")]
    public async Task Exclusive_source_is_validated()
    {
        var factory = new RefusedFactory();
        ProviderRegistry.Register(factory);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = factory.Id }));

        Assert.Contains("ExclusiveSource", refusal.Message, StringComparison.Ordinal);
    }

    // A factory over PostgreSQL's provider whose lanes the provider accepts and whose exclusive source it refuses.
    private sealed class RefusedFactory : IProviderFactory
    {
        public string Id { get; } = "unit-exclusive-refused-" + Guid.NewGuid().ToString("N");

        public ISqlProvider CreateProvider(OrmLiteOptions options) => PostgresProvider.Instance;

        public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => new DriverSource("Host=h;Database=d");

        public DbDataSource? CreateExclusiveDataSource(OrmLiteOptions options) =>
            new DriverSource("Host=h;Database=d;No Reset On Close=true");
    }
}
