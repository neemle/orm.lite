using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Doubles;

/// <summary>
/// A driver exception of the test's own, so the Unit tier needs no database driver: it carries the code a provider
/// double reads, the way a real provider reads SqlState or an extended result code, and a message that holds a row value.
/// </summary>
public sealed class DriverFault(string code, string message = "duplicate key (email)=(secret@example.org) already exists")
    : DbException(message)
{
    public string Code => code;

    public override string? SqlState => code;
}

/// <summary>A driver exception that no provider double of these tests recognises.</summary>
public sealed class UnknownFault() : DbException("a failure of some other driver");

/// <summary>A data source whose every command fails with the exception it was given; it records what it was asked.</summary>
public sealed class FaultingDataSource(Exception error) : DbDataSource
{
    public List<string> Executed { get; } = [];

    public override string ConnectionString => "faulting";

    protected override DbConnection CreateDbConnection() => new FaultingConnection(this);

    internal Exception Error => error;
}

public sealed class FaultingConnection(FaultingDataSource source) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ConnectionString { get; set; } = "faulting";

    public override string Database => "faulting";

    public override string DataSource => "faulting";

    public override string ServerVersion => "1";

    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName)
    {
    }

    public override void Close() => _state = ConnectionState.Closed;

    public override void Open() => _state = ConnectionState.Open;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FaultingTransaction(this, isolationLevel);

    protected override DbCommand CreateDbCommand() => new FaultingCommand(source, this);
}

public sealed class FaultingTransaction(DbConnection connection, IsolationLevel level) : DbTransaction
{
    public override IsolationLevel IsolationLevel => level;

    protected override DbConnection? DbConnection => connection;

    public override void Commit()
    {
    }

    public override void Rollback()
    {
    }
}

public sealed class FaultingCommand(FaultingDataSource source, FaultingConnection connection) : DbCommand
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

    public override void Cancel()
    {
    }

    public override void Prepare()
    {
    }

    protected override DbParameter CreateDbParameter() => new FakeParameter();

    public override int ExecuteNonQuery() => Fail<int>();

    public override object? ExecuteScalar() => Fail<object?>();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => Fail<DbDataReader>();

    private T Fail<T>() => throw Record();

    private Exception Record()
    {
        source.Executed.Add(CommandText);
        return source.Error;
    }
}
