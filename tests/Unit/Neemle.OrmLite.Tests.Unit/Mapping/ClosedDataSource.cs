using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Mapping;

// A data source that is never opened: the Unit tier renders statements over it and runs nothing.
internal sealed class ClosedDataSource : DbDataSource
{
    public override string ConnectionString => "";

    internal static OrmContext Context() => new(new ClosedDataSource(), PostgresProvider.Instance);

    protected override DbConnection CreateDbConnection() =>
        throw new InvalidOperationException("the Unit tier opens no connection");
}
