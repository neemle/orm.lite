using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// One lane's connections: each is journalled, and its commands answer an empty in-memory reader.
internal sealed class FakeSource(string lane, Journal journal) : DbDataSource
{
    internal string Lane => lane;

    public override string ConnectionString => "Data Source=secret-" + lane;

    internal Exception? OpenFailure { get; set; }

    internal Exception? ExecuteFailure { get; set; }

    // A failure of the one command whose text is the key, whatever the other commands do.
    internal Dictionary<string, Exception> FailureByText { get; } = [];

    // The reader every command answers instead of the empty in-memory one, when set.
    internal Func<DbDataReader>? Answer { get; set; }

    // True: a connection of this source begins a transaction (the guard of a table-scope operation); false it refuses,
    // as maintenance outside a guard runs outside any transaction.
    internal bool ScopeTransactions { get; set; }

    internal List<FakeTransaction> Transactions { get; } = [];

    // The answer of a scalar command (null answers no row), instead of the default 17, when set.
    internal Func<object?>? Scalar { get; set; }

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
