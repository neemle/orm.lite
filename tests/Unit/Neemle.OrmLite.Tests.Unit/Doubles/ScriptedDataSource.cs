using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Doubles;

// A data source that answers each command with the next scripted result (a table of rows, or a scalar) and records
// what it was asked. It opens no connection: a query that tries to is a fault of the test, not a database to reach.
internal sealed class ScriptedDataSource : DbDataSource
{
    private readonly Queue<object?> _results = new();

    internal List<(string Text, IReadOnlyList<(string Name, object? Value)> Parameters)> Executed { get; } = [];

    public override string ConnectionString => "scripted://unit";

    internal ScriptedDataSource Returns(DataTable rows)
    {
        _results.Enqueue(rows);
        return this;
    }

    internal ScriptedDataSource ReturnsScalar(object? value)
    {
        _results.Enqueue(new Scalar(value));
        return this;
    }

    internal object? Next() => _results.Dequeue();

    protected override DbConnection CreateDbConnection() =>
        throw new InvalidOperationException("the scripted data source opens no connection.");

    protected override DbCommand CreateDbCommand(string? commandText = null) =>
        new ScriptedCommand(this) { CommandText = commandText ?? "" };

    internal sealed record Scalar(object? Value);
}

internal sealed class ScriptedCommand(ScriptedDataSource source) : DbCommand
{
    private readonly ScriptedParameters _parameters = new();

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout { get; set; }

    public override CommandType CommandType { get; set; }

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection { get; set; }

    protected override DbParameterCollection DbParameterCollection => _parameters;

    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel()
    {
    }

    public override void Prepare()
    {
    }

    protected override DbParameter CreateDbParameter() => new ScriptedParameter();

    private object? Record()
    {
        source.Executed.Add((CommandText, _parameters.Items.Select(p => (p.ParameterName, p.Value)).ToList()));
        return source.Next();
    }

    public override int ExecuteNonQuery() => throw new NotSupportedException("the scripted commands only read.");

    public override object? ExecuteScalar() => ((ScriptedDataSource.Scalar)Record()!).Value;

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
        ((DataTable)Record()!).CreateDataReader();
}

internal sealed class ScriptedParameter : DbParameter
{
    public override DbType DbType { get; set; }

    public override ParameterDirection Direction { get; set; }

    public override bool IsNullable { get; set; }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ParameterName { get; set; } = "";

    public override int Size { get; set; }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string SourceColumn { get; set; } = "";

    public override bool SourceColumnNullMapping { get; set; }

    public override object? Value { get; set; }

    public override void ResetDbType()
    {
    }
}

internal sealed class ScriptedParameters : DbParameterCollection
{
    internal List<DbParameter> Items { get; } = [];

    public override int Count => Items.Count;

    public override object SyncRoot => Items;

    public override int Add(object value)
    {
        Items.Add((DbParameter)value);
        return Items.Count - 1;
    }

    public override void AddRange(Array values)
    {
        foreach (var value in values) Add(value);
    }

    public override void Clear() => Items.Clear();

    public override bool Contains(object value) => Items.Contains((DbParameter)value);

    public override bool Contains(string value) => Items.Any(p => p.ParameterName == value);

    public override void CopyTo(Array array, int index) => ((System.Collections.ICollection)Items).CopyTo(array, index);

    public override System.Collections.IEnumerator GetEnumerator() => Items.GetEnumerator();

    public override int IndexOf(object value) => Items.IndexOf((DbParameter)value);

    public override int IndexOf(string parameterName) => Items.FindIndex(p => p.ParameterName == parameterName);

    public override void Insert(int index, object value) => Items.Insert(index, (DbParameter)value);

    public override void Remove(object value) => Items.Remove((DbParameter)value);

    public override void RemoveAt(int index) => Items.RemoveAt(index);

    public override void RemoveAt(string parameterName) => Items.RemoveAt(IndexOf(parameterName));

    protected override DbParameter GetParameter(int index) => Items[index];

    protected override DbParameter GetParameter(string parameterName) => Items[IndexOf(parameterName)];

    protected override void SetParameter(int index, DbParameter value) => Items[index] = value;

    protected override void SetParameter(string parameterName, DbParameter value) => Items[IndexOf(parameterName)] = value;
}
