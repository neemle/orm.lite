using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

internal sealed class FakeCommand(FakeConnection connection, FakeSource source) : DbCommand
{
    private int _timeout = 30;

    internal bool TimeoutSet { get; private set; }

    internal CancellationToken ExecuteToken { get; private set; }

    internal DbDataReader? Reader { get; private set; }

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

    protected override DbParameterCollection DbParameterCollection { get; } = new Doubles.FakeParameterCollection();

    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel() => throw new NotSupportedException();

    public override int ExecuteNonQuery() => throw new NotSupportedException();

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override void Prepare() => throw new NotSupportedException();

    protected override DbParameter CreateDbParameter() => new Doubles.FakeParameter();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
        throw new NotSupportedException("the maintenance core executes asynchronously.");

    protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior,
        CancellationToken cancellationToken)
    {
        source.Journal.Add("execute:" + CommandText);
        ExecuteToken = cancellationToken;
        if (source.FailureByText.TryGetValue(CommandText, out var keyed)) throw keyed;
        if (source.ExecuteFailure is not null) throw source.ExecuteFailure;
        Reader = source.Answer?.Invoke() ?? new DataTableReader(new DataTable());
        return Task.FromResult(Reader);
    }

    public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
    {
        RecordOrdinaryExecution(cancellationToken);
        return Task.FromResult(3);
    }

    public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
    {
        RecordOrdinaryExecution(cancellationToken);
        return Task.FromResult<object?>(source.Scalar is { } answer ? answer() : 17L);
    }

    private void RecordOrdinaryExecution(CancellationToken cancellationToken)
    {
        source.Journal.Add("execute:" + CommandText);
        ExecuteToken = cancellationToken;
        if (source.FailureByText.TryGetValue(CommandText, out var keyed)) throw keyed;
        if (source.ExecuteFailure is not null) throw source.ExecuteFailure;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) IsDisposed = true;
        base.Dispose(disposing);
    }
}
