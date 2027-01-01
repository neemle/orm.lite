using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

internal sealed class RecordingConnection : DbConnection
{
    internal List<RecordingCommand> Commands { get; } = [];

    internal List<SentCommand> Executed { get; } = [];

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ConnectionString { get; set; } = "recording";

    public override string Database => "recording";

    public override string DataSource => "recording";

    public override string ServerVersion => "1";

    public override ConnectionState State => ConnectionState.Open;

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    public override void Open() => throw new NotSupportedException();

    public override void Close()
    {
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new RecordingTransaction(this);

    protected override DbCommand CreateDbCommand()
    {
        var command = new RecordingCommand(this);
        Commands.Add(command);
        return command;
    }

    private sealed class RecordingTransaction(DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => throw new NotSupportedException();

        public override void Rollback() => throw new NotSupportedException();
    }
}

internal sealed record SentCommand(
    RecordingCommand Command,
    string Text,
    int Timeout,
    DbTransaction? Transaction,
    IReadOnlyList<(string Name, object? Value)> Parameters);

internal sealed class RecordingCommand(RecordingConnection connection) : DbCommand
{
    private readonly FakeParameterCollection _parameters = new();

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout { get; set; } = 30;

    public override CommandType CommandType { get; set; } = CommandType.Text;

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection { get; set; } = connection;

    protected override DbParameterCollection DbParameterCollection => _parameters;

    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel() => throw new NotSupportedException();

    public override void Prepare() => throw new NotSupportedException();

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override int ExecuteNonQuery()
    {
        var parameters = _parameters.Cast<DbParameter>().Select(p => (p.ParameterName, p.Value)).ToList();
        ((RecordingConnection)Connection!).Executed.Add(
            new SentCommand(this, CommandText, CommandTimeout, Transaction, parameters));
        return 1;
    }

    protected override DbParameter CreateDbParameter() => new FakeParameter();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
}
