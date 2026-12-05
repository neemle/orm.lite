using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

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
        if (source.ScopeTransactions)
        {
            var transaction = new FakeTransaction(this, source.Journal);
            source.Transactions.Add(transaction);
            return transaction;
        }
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
