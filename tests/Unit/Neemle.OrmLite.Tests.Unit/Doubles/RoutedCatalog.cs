using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Doubles;

/// <summary>
/// A scripted catalogue: every command is recorded and answered by what its text asks for (the router returns the rows
/// for that text, or null for none), so a planner that reads in another order still gets the right answers. Nothing is
/// opened and no engine is involved.
/// </summary>
internal sealed class RoutedCatalog(Func<string, DataTable?> route)
{
    public List<string> Executed { get; } = [];

    public Func<string, DataTable?> Route { get; set; } = route;

    public RoutedConnection Connection() => new(this);

    public sealed class Transaction(DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;

        protected override DbConnection DbConnection => connection;

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }
    }

    public sealed class RoutedConnection(RoutedCatalog owner) : DbConnection
    {
        public RoutedCatalog Owner => owner;

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = "routed";

        public override string Database => "routed";

        public override string DataSource => "routed";

        public override string ServerVersion => "1";

        public override ConnectionState State => ConnectionState.Open;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close()
        {
        }

        public override void Open()
        {
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new Transaction(this);

        protected override DbCommand CreateDbCommand() => new RoutedCommand(this);
    }

    private sealed class RoutedCommand(RoutedConnection connection) : DbCommand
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

        public override int ExecuteNonQuery()
        {
            connection.Owner.Executed.Add(CommandText);
            return 1;
        }

        public override object? ExecuteScalar()
        {
            connection.Owner.Executed.Add(CommandText);
            return null;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            connection.Owner.Executed.Add(CommandText);
            return new DataTableReader(connection.Owner.Route(CommandText) ?? new DataTable());
        }
    }
}
