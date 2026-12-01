#nullable enable
using System.Data.Common;

namespace Neemle.OrmLite;

// Where a typed statement runs: a context (its data source, no connection of its own yet) or a unit of work (its
// connection and transaction). One shape for both, so TypedStatements is written once.
internal readonly record struct StatementSite(
    ISqlProvider Provider,
    DbDataSource? DataSource,
    DbConnection? Connection,
    DbTransaction? Transaction,
    bool ReadsOnly)
{
    internal StatementExecutor Executor()
    {
        var executor = new StatementExecutor(DataSource, new RenderState(Provider, string.Empty, static name => name, []))
        {
            ReadsOnly = ReadsOnly,
        };
        if (Connection is not null) executor.On(Connection, Transaction);
        return executor;
    }
}
