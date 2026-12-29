using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Neemle.OrmLite.Tests.Unit.Maintenance;

namespace Neemle.OrmLite.Tests.Unit.Diagnostics;

public sealed class CommandRunAllocationTests
{
    private const int Calls = 1000;

    [Fact(DisplayName = "ORML-641 the graph-save scalar of a command that is not leased allocates nothing")]
    public void Unleased_graph_save_scalar_allocates_nothing()
    {
        using var command = new ProbeCommand(null);
        using var cancellation = new CancellationTokenSource();
        for (var i = 0; i < Calls; i++) _ = command.RunGraphSaveScalarAsync(cancellation.Token);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++) _ = command.RunGraphSaveScalarAsync(cancellation.Token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < Calls * 8, $"{allocated} bytes over {Calls} calls");
    }

    [Fact(DisplayName = "ORML-641 the graph-save non-query of a command that is not leased allocates nothing")]
    public void Unleased_graph_save_non_query_allocates_nothing()
    {
        using var command = new ProbeCommand(null);
        for (var i = 0; i < Calls; i++) _ = command.RunGraphSaveNonQueryAsync(CancellationToken.None);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++) _ = command.RunGraphSaveNonQueryAsync(CancellationToken.None);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < Calls * 8, $"{allocated} bytes over {Calls} calls");
    }

    [Fact(DisplayName = "ORML-641 a leased reader hands the caller's command behavior to the driver and reports the statement")]
    public async Task Leased_reader_keeps_the_callers_behavior()
    {
        var source = new ProbeSource();
        var factory = new ProbeFactory("probe-" + Guid.NewGuid().ToString("N"), source);
        ProviderRegistry.Register(factory);
        var options = new OrmLiteOptions { Provider = factory.Id };
        var sink = new RecordingSink();
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Information;
        await using var context = await OrmLite.OpenAsync(options);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();

        await using var reader = await command.RunReaderAsync(StatementKind.Read, default, CommandBehavior.SingleRow);

        Assert.Equal(CommandBehavior.SingleRow, source.Behavior);
        Assert.Single(sink.Statements);
    }

    private sealed class ProbeFactory(string id, ProbeSource source) : IProviderFactory
    {
        public string Id => id;

        public ISqlProvider CreateProvider(OrmLiteOptions options) => new ScriptedProvider(new Journal());

        public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => source;
    }

    private sealed class ProbeSource : DbDataSource
    {
        public CommandBehavior? Behavior { get; set; }

        public override string ConnectionString => "probe";

        protected override DbConnection CreateDbConnection() => new ProbeConnection(this);
    }

    private sealed class ProbeConnection(ProbeSource source) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = "probe";

        public override string Database => "probe";

        public override string DataSource => "probe";

        public override string ServerVersion => "1";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close() => _state = ConnectionState.Closed;

        public override void Open() => _state = ConnectionState.Open;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => new ProbeCommand(source) { Connection = this };
    }

    private sealed class ProbeCommand(ProbeSource? source) : DbCommand
    {
        private static readonly Task<object?> Answer = Task.FromResult<object?>(null);

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; } = CommandType.Text;

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }

        protected override DbParameterCollection DbParameterCollection { get; } = new FakeParameterCollection();

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override void Prepare()
        {
        }

        public override int ExecuteNonQuery() => 0;

        public override object? ExecuteScalar() => null;

        public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken) => Answer;

        protected override DbParameter CreateDbParameter() => new FakeParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            source!.Behavior = behavior;
            return new DataTableReader(new DataTable());
        }
    }
}
