using System.Collections;
using System.Data;
using System.Data.Common;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// Every effect a maintenance call has on the doubles, in order.
internal sealed class Journal
{
    private readonly List<string> _entries = [];

    internal IReadOnlyList<string> Entries => _entries;

    internal void Add(string entry) => _entries.Add(entry);

    internal int Count(string entry) => _entries.Count(e => e == entry);
}

internal sealed class RecordingSink : IOrmDiagnosticsSink
{
    internal List<StatementEvent> Statements { get; } = [];

    public void OnStatement(StatementEvent statement) => Statements.Add(statement);

    public void OnTransaction(TransactionEvent transaction)
    {
    }
}

// A provider with the maintenance port whose gate, rendering and answer reading are scripted and journalled.
internal sealed class ScriptedProvider(Journal journal) : ISqlProvider, IMaintenanceProvider
{
    public string Id => "scripted";

    public CapabilitySet Capabilities { get; init; } = CapabilitySet.Everything();

    public ISerializer CreateSerializer() => throw new NotSupportedException("the scripted provider renders no query.");

    internal Exception? GateFailure { get; init; }

    internal bool GateIsNoOp { get; init; }

    internal CancellationToken GateToken { get; private set; }

    public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default)
    {
        journal.Add("gate");
        GateToken = ct;
        if (GateFailure is not null) throw GateFailure;
        return ValueTask.FromResult<IAsyncDisposable?>(GateIsNoOp ? null : new Release(journal));
    }

    public bool CheckpointsBeforeVacuum { get; init; }

    public string RenderCheckpoint() => "checkpoint";

    public string RenderVacuum() => "vacuum";

    public string RenderAnalyze(EntityDescriptor? table) => "analyze " + (table?.Table ?? "*");

    public string RenderReindex(EntityDescriptor? table, IndexDescriptor? index) =>
        "reindex " + (table?.Table ?? index?.Name ?? "*");

    public string RenderIntegrityCheck(int maxFindings) => "integrity " + maxFindings;

    internal Queue<MaintenanceStatus> Checkpoints { get; } = new();

    internal IntegrityCheckResult Integrity { get; init; } = new(MaintenanceStatus.Completed, [], false);

    internal Exception? ReadFailure { get; init; }

    internal CancellationToken ReadToken { get; private set; }

    internal int? MaxFindingsRead { get; private set; }

    public ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct)
    {
        journal.Add("read");
        ReadToken = ct;
        if (ReadFailure is not null) throw ReadFailure;
        return ValueTask.FromResult(Checkpoints.Count > 0 ? Checkpoints.Dequeue() : MaintenanceStatus.Completed);
    }

    public ValueTask<IntegrityCheckResult> ReadIntegrityCheckAsync(DbDataReader reader, int maxFindings, CancellationToken ct)
    {
        journal.Add("read");
        ReadToken = ct;
        MaxFindingsRead = maxFindings;
        if (ReadFailure is not null) throw ReadFailure;
        return ValueTask.FromResult(Integrity);
    }

    private sealed class Release(Journal journal) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            journal.Add("gate-release");
            return default;
        }
    }
}

// A provider that knows nothing of maintenance.
internal sealed class PortlessProvider : ISqlProvider
{
    public string Id => "portless";

    public CapabilitySet Capabilities { get; } = CapabilitySet.Everything();

    public ISerializer CreateSerializer() => throw new NotSupportedException("the portless provider renders nothing.");
}

// The port with nothing implemented: every member is its default.
internal sealed class BarePort : IMaintenanceProvider;

// One lane's connections: each is journalled, and its commands answer an empty in-memory reader.
internal sealed class FakeSource(string lane, Journal journal) : DbDataSource
{
    internal string Lane => lane;

    public override string ConnectionString => "Data Source=secret-" + lane;

    internal Exception? OpenFailure { get; set; }

    internal Exception? ExecuteFailure { get; set; }

    internal List<FakeConnection> Connections { get; } = [];

    internal List<FakeCommand> Commands { get; } = [];

    internal Journal Journal => journal;

    protected override DbConnection CreateDbConnection()
    {
        var connection = new FakeConnection(this);
        Connections.Add(connection);
        return connection;
    }
}

internal sealed class FakeConnection(FakeSource source) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    internal CancellationToken OpenToken { get; private set; }

    internal bool IsDisposed { get; private set; }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ConnectionString { get; set; } = source.ConnectionString;

    public override string Database => "fake";

    public override string DataSource => source.Lane;

    public override string ServerVersion => "0";

    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    public override void Open() => throw new NotSupportedException("the maintenance core opens asynchronously.");

    public override Task OpenAsync(CancellationToken cancellationToken)
    {
        source.Journal.Add("open:" + source.Lane);
        OpenToken = cancellationToken;
        if (source.OpenFailure is not null) throw source.OpenFailure;
        _state = ConnectionState.Open;
        return Task.CompletedTask;
    }

    public override void Close()
    {
        if (_state == ConnectionState.Closed) return;
        _state = ConnectionState.Closed;
        source.Journal.Add("close");
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        source.Journal.Add("begin");
        throw new NotSupportedException("maintenance runs outside any transaction.");
    }

    protected override DbCommand CreateDbCommand()
    {
        var command = new FakeCommand(this, source);
        source.Commands.Add(command);
        return command;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            Close();
            IsDisposed = true;
            source.Journal.Add("dispose-connection");
        }
        base.Dispose(disposing);
    }
}

internal sealed class FakeCommand(FakeConnection connection, FakeSource source) : DbCommand
{
    private int _timeout = 30;

    internal bool TimeoutSet { get; private set; }

    internal CancellationToken ExecuteToken { get; private set; }

    internal DataTableReader? Reader { get; private set; }

    internal bool IsDisposed { get; private set; }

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

    public override void Cancel() => throw new NotSupportedException();

    public override int ExecuteNonQuery() => throw new NotSupportedException();

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override void Prepare() => throw new NotSupportedException();

    protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
        throw new NotSupportedException("the maintenance core executes asynchronously.");

    protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
    {
        source.Journal.Add("execute:" + CommandText);
        ExecuteToken = cancellationToken;
        if (source.ExecuteFailure is not null) throw source.ExecuteFailure;
        Reader = new DataTableReader(new DataTable());
        return Task.FromResult<DbDataReader>(Reader);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) IsDisposed = true;
        base.Dispose(disposing);
    }
}

// Maintenance commands carry no parameters.
internal sealed class NoParameters : DbParameterCollection
{
    public override int Count => 0;

    public override object SyncRoot { get; } = new();

    public override int Add(object value) => throw new NotSupportedException();

    public override void AddRange(Array values) => throw new NotSupportedException();

    public override void Clear()
    {
    }

    public override bool Contains(object value) => false;

    public override bool Contains(string value) => false;

    public override void CopyTo(Array array, int index)
    {
    }

    public override IEnumerator GetEnumerator() => Array.Empty<object>().GetEnumerator();

    public override int IndexOf(object value) => -1;

    public override int IndexOf(string parameterName) => -1;

    public override void Insert(int index, object value) => throw new NotSupportedException();

    public override void Remove(object value) => throw new NotSupportedException();

    public override void RemoveAt(int index) => throw new NotSupportedException();

    public override void RemoveAt(string parameterName) => throw new NotSupportedException();

    protected override DbParameter GetParameter(int index) => throw new NotSupportedException();

    protected override DbParameter GetParameter(string parameterName) => throw new NotSupportedException();

    protected override void SetParameter(int index, DbParameter value) => throw new NotSupportedException();

    protected override void SetParameter(string parameterName, DbParameter value) => throw new NotSupportedException();
}

// A context over the three lanes of fake sources, behind the library's gated data source with a recording sink.
internal sealed class Rig
{
    private Rig(Journal journal, ISqlProvider provider)
    {
        Journal = journal;
        Provider = provider;
        Request = new FakeSource("request", journal);
        Background = new FakeSource("background", journal);
        Ops = new FakeSource("ops", journal);
        var factory = new RigFactory("rig-" + Guid.NewGuid().ToString("N"), this);
        ProviderRegistry.Register(factory);
        var options = new OrmLiteOptions { Provider = factory.Id };
        options.Diagnostics.Sink = Sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Information;
        // The factory initializes nothing, so the public open completes synchronously.
        Context = OrmLite.OpenAsync(options).GetAwaiter().GetResult();
    }

    internal Journal Journal { get; }

    internal ISqlProvider Provider { get; }

    internal ScriptedProvider Scripted => (ScriptedProvider)Provider;

    internal FakeSource Request { get; }

    internal FakeSource Background { get; }

    internal FakeSource Ops { get; }

    internal RecordingSink Sink { get; } = new();

    internal OrmContext Context { get; }

    internal OrmMaintenance Maintenance => Context.Maintenance;

    internal IEnumerable<string> Executed => Journal.Entries.Where(e => e.StartsWith("execute:", StringComparison.Ordinal));

    internal static Rig Of(Func<Journal, ScriptedProvider>? provider = null)
    {
        var journal = new Journal();
        return new Rig(journal, provider?.Invoke(journal) ?? new ScriptedProvider(journal));
    }

    internal static Rig Portless() => new(new Journal(), new PortlessProvider());

    // Opens the rig's lanes through the library's public composition path (OrmLite.OpenAsync).
    private sealed class RigFactory(string id, Rig rig) : IProviderFactory
    {
        public string Id => id;

        public ISqlProvider CreateProvider(OrmLiteOptions options) => rig.Provider;

        public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => lane switch
        {
            DbLaneKind.Request => rig.Request,
            DbLaneKind.Background => rig.Background,
            _ => rig.Ops,
        };
    }
}

internal static class Fixtures
{
    internal static EntityDescriptor Table(string name) => EntityDescriptor.Of("Fixture" + name, name, true);

    internal static IndexDescriptor Index(string name) => new(name, false, false, [], []);

    // Each public operation, called with its default request and the given token.
    internal static readonly (string Name, Func<OrmMaintenance, CancellationToken, Task> Call)[] Operations =
    [
        ("CheckpointAsync", (m, ct) => m.CheckpointAsync(null, ct)),
        ("VacuumAsync", (m, ct) => m.VacuumAsync(null, ct)),
        ("AnalyzeAsync", (m, ct) => m.AnalyzeAsync(null, ct)),
        ("ReindexAsync", (m, ct) => m.ReindexAsync(null, ct)),
        ("CheckIntegrityAsync", (m, ct) => m.CheckIntegrityAsync(null, ct)),
    ];

    internal static TheoryData<string> OperationNames() => new(Operations.Select(o => o.Name));

    internal static Func<OrmMaintenance, CancellationToken, Task> Call(string name) => Operations.Single(o => o.Name == name).Call;
}
