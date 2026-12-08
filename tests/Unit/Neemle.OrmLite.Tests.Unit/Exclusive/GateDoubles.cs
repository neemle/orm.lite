using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Maintenance;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// Every effect an exclusive-scope test provokes on the doubles, in order. Safe for the concurrent flows of one test.
internal sealed class GateLog
{
    private readonly List<string> _entries = [];

    internal IReadOnlyList<string> Entries
    {
        get
        {
            lock (_entries) return _entries.ToArray();
        }
    }

    internal void Add(string entry)
    {
        lock (_entries) _entries.Add(entry);
    }

    internal int Count(string entry) => Entries.Count(e => e == entry);

    internal int IndexOf(string entry) => Entries.ToList().IndexOf(entry);
}

// The provider of the exclusive-scope tests: the maintenance port, with the database key and the cross-process enter
// and exit commands chosen by the test, and the write-gate and actor-stamp calls counted.
internal sealed class GateProvider(GateLog log) : ISqlProvider, IMaintenanceProvider, ISchemaDiffProvider
{
    private int _writeGates;

    public string Id => "gate-double";

    public CapabilitySet Capabilities { get; init; } = TestCapabilities.All(Support.Native);

    public ISerializer CreateSerializer() => Postgres.PostgresProvider.Instance.CreateSerializer();

    internal string? Key { get; init; }

    internal string? Enter { get; init; }

    internal string? Exit { get; init; }

    internal Exception? StampFailure { get; set; }

    internal int WriteGates => Volatile.Read(ref _writeGates);

    public string? DatabaseKeyOf(DbDataSource source) => Key;

    public string? RenderExclusiveEnter() => Enter;

    public string? RenderExclusiveExit() => Exit;

    public string RenderCheckpoint() => "checkpoint";

    public string RenderVacuum() => "vacuum";

    public ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct) =>
        ValueTask.FromResult(MaintenanceStatus.Completed);

    // The schema diff port: an observation of a database without the target's one table, taken on the connection the metadata open leased.
    public Task<SchemaDiffObservation> InspectAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct)
    {
        log.Add("inspect");
        var none = SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known([]);
        SchemaObservedTable[] tables = [new("items", SchemaFact<bool>.Known(false), [], new(none, none, none, none))];
        return Task.FromResult(SchemaDiffObservation.FromFacts(new("unit-database", Id + ":schema-diff-v1", true), tables,
            new(SchemaFact<bool>.Known(true), SchemaFact<IReadOnlyList<string>>.Known([])),
            new(request.Target, Id + ":schema-diff-v1")));
    }

    public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct) => throw new NotSupportedException("the gate double applies no diff.");

    public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _writeGates);
        log.Add("write-gate");
        return ValueTask.FromResult<IAsyncDisposable?>(null);
    }

    public Task ClearActorAsync(DbConnection connection, CancellationToken ct) =>
        StampFailure is { } failure ? Task.FromException(failure) : Task.CompletedTask;
}

// One lane's connections. A test hooks the open and each command to hold it, and may stop the connections raising the
// state changes a real driver raises (the lease releases on them).
internal sealed class GateSource(string lane, GateLog log) : DbDataSource
{
    private int _opens;

    internal string Lane => lane;

    internal GateLog Log => log;

    public override string ConnectionString => "Data Source=secret-" + lane;

    internal int Opens => Volatile.Read(ref _opens);

    internal Exception? OpenFailure { get; set; }

    internal Func<CancellationToken, Task>? OnOpen { get; set; }

    internal Func<string, CancellationToken, Task>? OnExecute { get; set; }

    internal Exception? ExecuteFailure { get; set; }

    // The rows a read answers; none when null.
    internal DataTable? Rows { get; set; }

    internal bool RaisesStateChanges { get; set; } = true;

    // A connection whose disposal fails after it has closed.
    internal Exception? DisposeFailure { get; set; }

    internal List<GateConnection> Connections { get; } = [];

    internal List<GateCommand> Commands { get; } = [];

    // Each command run, with whether its token could be cancelled.
    internal List<(string Text, bool Cancelable)> Executed { get; } = [];

    internal void CountOpen() => Interlocked.Increment(ref _opens);

    private int _open;
    private int _peakOpen;

    // The connections open at once on this source, and the most there ever were.
    internal int OpenNow => Volatile.Read(ref _open);

    internal int PeakOpen => Volatile.Read(ref _peakOpen);

    internal void Entered()
    {
        var now = Interlocked.Increment(ref _open);
        int peak;
        while (now > (peak = Volatile.Read(ref _peakOpen)) && Interlocked.CompareExchange(ref _peakOpen, now, peak) != peak)
        {
        }
    }

    internal void Left() => Interlocked.Decrement(ref _open);

    protected override DbConnection CreateDbConnection()
    {
        var connection = new GateConnection(this);
        lock (Connections) Connections.Add(connection);
        return connection;
    }
}

internal sealed class GateConnection(GateSource source) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    internal bool IsDisposed { get; private set; }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ConnectionString { get; set; } = source.ConnectionString;

    public override string Database => "gate";

    public override string DataSource => source.Lane;

    public override string ServerVersion => "0";

    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    public override void Open() => throw new NotSupportedException("the gate opens asynchronously.");

    public override async Task OpenAsync(CancellationToken cancellationToken)
    {
        source.CountOpen();
        source.Log.Add("open:" + source.Lane);
        if (source.OnOpen is { } hold) await hold(cancellationToken);
        if (source.OpenFailure is { } failure) throw failure;
        Change(ConnectionState.Open);
    }

    public override void Close()
    {
        if (_state == ConnectionState.Closed) return;
        source.Log.Add("close:" + source.Lane);
        Change(ConnectionState.Closed);
    }

    // The state change a driver raises when it closes; the same change twice, as a driver that reports a broken
    // connection and then its close would.
    internal void RaiseClosed() =>
        OnStateChange(new StateChangeEventArgs(ConnectionState.Open, ConnectionState.Closed));

    // The state change a driver raises when a connection breaks: the connection is gone but its close has not come yet.
    internal void RaiseBroken() =>
        OnStateChange(new StateChangeEventArgs(ConnectionState.Open, ConnectionState.Broken));

    private void Change(ConnectionState next)
    {
        var previous = _state;
        _state = next;
        if (next == ConnectionState.Open) source.Entered();
        else if (next == ConnectionState.Closed && previous == ConnectionState.Open) source.Left();
        if (source.RaisesStateChanges) OnStateChange(new StateChangeEventArgs(previous, next));
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
        throw new NotSupportedException("the gate double runs outside any transaction.");

    protected override DbCommand CreateDbCommand()
    {
        var command = new GateCommand(this, source);
        lock (source.Commands) source.Commands.Add(command);
        return command;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            Close();
            IsDisposed = true;
            source.Log.Add("dispose-connection:" + source.Lane);
            if (source.DisposeFailure is { } failure) throw failure;
        }
        base.Dispose(disposing);
    }
}

internal sealed class GateCommand(GateConnection connection, GateSource source) : DbCommand
{
    private int _timeout = 30;

    internal bool TimeoutSet { get; private set; }

    internal GateConnection Owner => connection;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout
    {
        get => _timeout;
        set
        {
            _timeout = value;
            TimeoutSet = true;
        }
    }

    public override CommandType CommandType { get; set; } = CommandType.Text;

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection
    {
        get => connection;
        set => throw new NotSupportedException();
    }

    protected override DbParameterCollection DbParameterCollection { get; } = new NoParameters();

    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel()
    {
    }

    public override int ExecuteNonQuery() => throw new NotSupportedException();

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override void Prepare()
    {
    }

    protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
        throw new NotSupportedException("the gate double executes asynchronously.");

    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior,
        CancellationToken cancellationToken)
    {
        await RunAsync(cancellationToken);
        return new DataTableReader(source.Rows ?? new DataTable());
    }

    public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
    {
        await RunAsync(cancellationToken);
        return 1;
    }

    public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
    {
        await RunAsync(cancellationToken);
        return 1L;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        source.Log.Add("execute:" + CommandText);
        lock (source.Executed) source.Executed.Add((CommandText, ct.CanBeCanceled));
        if (source.OnExecute is { } hook) await hook(CommandText, ct);
        if (source.ExecuteFailure is { } failure) throw failure;
    }
}

// A driver failure of the kind the exit command of a lost session raises.
internal sealed class GateDbException(string message) : DbException(message);
