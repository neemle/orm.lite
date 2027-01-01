using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

internal sealed class ConnectionStringSource(string connectionString) : DbDataSource
{
    public override string ConnectionString => connectionString;

    protected override DbConnection CreateDbConnection() =>
        throw new InvalidOperationException("this source opens no connection.");
}
