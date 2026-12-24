using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

internal sealed class OnlineDriver : DbDataSource
{
    public List<string> Lines { get; } = [];

    public List<string> Applied { get; } = [];

    public (string Fragment, Exception Error)? Failure { get; set; }

    public Action? OnCommit { get; set; }

    public Queue<object?[]?> Catalog { get; } = new();

    public override string ConnectionString => "online://migrations";

    protected override DbConnection CreateDbConnection() => new Connection(this);

    private void Record(string text, int timeout)
    {
        Lines.Add($"[{timeout}] {text}");
        if (Failure is { } failure && text.Contains(failure.Fragment, StringComparison.Ordinal)) throw failure.Error;
    }

    private DataTableReader CatalogAnswer()
    {
        var rows = new DataTable();
        rows.Columns.Add("kind", typeof(string));
        rows.Columns.Add("taken", typeof(bool));
        rows.Columns.Add("valid", typeof(bool));
        rows.Columns.Add("owner", typeof(string));
        rows.Columns.Add("same", typeof(bool));
        if (Catalog.Dequeue() is { } row) rows.Rows.Add(row);
        return rows.CreateDataReader();
    }

    private sealed class Connection(OnlineDriver driver) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;

        [AllowNull]
        public override string ConnectionString { get; set; } = "online://migrations";

        public override string Database => "online";

        public override string DataSource => "online";

        public override string ServerVersion => "1";

        public override ConnectionState State => _state;

        public OnlineDriver Driver => driver;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Open() => _state = ConnectionState.Open;

        public override void Close() => _state = ConnectionState.Closed;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            driver.Lines.Add("BEGIN");
            return new Transaction(this);
        }

        protected override DbCommand CreateDbCommand() => new Command(this);
    }

    private sealed class Transaction(Connection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        protected override DbConnection DbConnection => connection;

        public override void Commit()
        {
            connection.Driver.Lines.Add("COMMIT");
            connection.Driver.OnCommit?.Invoke();
        }

        public override void Rollback() => connection.Driver.Lines.Add("ROLLBACK");
    }

    private sealed class Command(Connection connection) : DbCommand
    {
        private readonly DriverParameters _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; } = 30;

        public override CommandType CommandType { get; set; }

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

        protected override DbParameter CreateDbParameter() => new DriverParameter();

        public override int ExecuteNonQuery()
        {
            connection.Driver.Record(CommandText, CommandTimeout);
            return 1;
        }

        public override object? ExecuteScalar()
        {
            connection.Driver.Record(CommandText, CommandTimeout);
            return null;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            connection.Driver.Record(CommandText, CommandTimeout);
            if (CommandText.Contains("pg_index", StringComparison.Ordinal)) return connection.Driver.CatalogAnswer();
            var rows = new DataTable();
            rows.Columns.Add("version", typeof(string));
            foreach (var version in connection.Driver.Applied) rows.Rows.Add(version);
            return rows.CreateDataReader();
        }
    }
}
