using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration;

// Test doubles of the ADO.NET driver surface: nothing here touches a file, a server or the network. They record what
// the library asked of the driver, so a test can say what reached it and, as important, what did not.
internal sealed class DriverLog
{
    public List<string> ConnectionStrings { get; } = [];

    public List<string> Commands { get; } = [];

    public List<IsolationLevel> Begun { get; } = [];

    public int Opens => ConnectionStrings.Count;

    public int Created { get; set; }
}

internal sealed class DriverSource(string connectionString, DriverLog? log = null) : DbDataSource
{
    public DriverLog Log { get; } = log ?? new DriverLog();

    public override string ConnectionString => connectionString;

    protected override DbConnection CreateDbConnection()
    {
        Log.Created++;
        return new DriverConnection(Log) { ConnectionString = connectionString };
    }

    public bool Disposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}

internal sealed class DriverConnection(DriverLog log) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    [AllowNull]
    public override string ConnectionString { get; set; } = "";

    public override string Database => "fake";

    public override string DataSource => "fake";

    public override string ServerVersion => "1";

    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    public override void Open()
    {
        log.ConnectionStrings.Add(ConnectionString);
        _state = ConnectionState.Open;
    }

    public override Task OpenAsync(CancellationToken cancellationToken)
    {
        Open();
        return Task.CompletedTask;
    }

    public override void Close() => _state = ConnectionState.Closed;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        log.Begun.Add(isolationLevel);
        return new DriverTransaction(this, isolationLevel);
    }

    protected override DbCommand CreateDbCommand() => new DriverCommand(log) { Connection = this };
}

internal sealed class DriverTransaction(DbConnection connection, IsolationLevel level) : DbTransaction
{
    public override IsolationLevel IsolationLevel => level;

    protected override DbConnection DbConnection => connection;

    public override void Commit()
    {
    }

    public override void Rollback()
    {
    }
}

internal sealed class DriverCommand(DriverLog log) : DbCommand
{
    [AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout { get; set; }

    public override CommandType CommandType { get; set; }

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection { get; set; }

    protected override DbParameterCollection DbParameterCollection { get; } = new DriverParameters();

    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel()
    {
    }

    public override int ExecuteNonQuery()
    {
        log.Commands.Add(CommandText);
        return 0;
    }

    public override object? ExecuteScalar()
    {
        log.Commands.Add(CommandText);
        return null;
    }

    public override void Prepare()
    {
    }

    protected override DbParameter CreateDbParameter() => new DriverParameter();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        log.Commands.Add(CommandText);
        return new DataTable().CreateDataReader();
    }
}

internal sealed class DriverParameters : DbParameterCollection
{
    private readonly List<object> _items = [];

    public override int Count => _items.Count;

    public override object SyncRoot => _items;

    public override int Add(object value)
    {
        _items.Add(value);
        return _items.Count - 1;
    }

    public override void AddRange(Array values)
    {
        foreach (var value in values) Add(value);
    }

    public override void Clear() => _items.Clear();

    public override bool Contains(object value) => _items.Contains(value);

    public override bool Contains(string value) => false;

    public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);

    public override IEnumerator GetEnumerator() => _items.GetEnumerator();

    public override int IndexOf(object value) => _items.IndexOf(value);

    public override int IndexOf(string parameterName) => -1;

    public override void Insert(int index, object value) => _items.Insert(index, value);

    public override void Remove(object value) => _items.Remove(value);

    public override void RemoveAt(int index) => _items.RemoveAt(index);

    public override void RemoveAt(string parameterName) => throw new NotSupportedException();

    protected override DbParameter GetParameter(int index) => (DbParameter)_items[index];

    protected override DbParameter GetParameter(string parameterName) => throw new NotSupportedException();

    protected override void SetParameter(int index, DbParameter value) => _items[index] = value;

    protected override void SetParameter(string parameterName, DbParameter value) => throw new NotSupportedException();
}

internal sealed class DriverParameter : DbParameter
{
    public override DbType DbType { get; set; }

    public override ParameterDirection Direction { get; set; }

    public override bool IsNullable { get; set; }

    [AllowNull]
    public override string ParameterName { get; set; } = "";

    [AllowNull]
    public override string SourceColumn { get; set; } = "";

    public override object? Value { get; set; }

    public override bool SourceColumnNullMapping { get; set; }

    public override int Size { get; set; }

    public override void ResetDbType()
    {
    }
}

// The row every query test of this tier reads: registered by hand, as the generator would.
public sealed record UnitRow(Guid Id, string Name)
{
    public const string Table = "unit_rows";

    public static void Register() => OrmMeta.Register<UnitRow>(Table, Column, ["id", "name"]);

    public static UnitRow Map(DbDataReader reader) => new(reader.GetGuid(0), reader.GetString(1));

    public static EntityDescriptor Descriptor() => EntityDescriptor.Of(nameof(UnitRow), Table, false)
        .Property(nameof(Id), "id", ColumnType.Uuid, false, true)
        .Property(nameof(Name), "name", ColumnType.Text, false, false);

    private static string Column(string member) => member switch
    {
        nameof(Id) => "id",
        nameof(Name) => "name",
        _ => throw new ArgumentOutOfRangeException(nameof(member), member, "unknown member"),
    };
}
