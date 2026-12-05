using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// Two PostgreSQL database names that differ only in case are two databases: they must not meet in one gate.
public sealed class PostgresDatabaseNameCaseGateTests
{
    private sealed class TextSource(string text) : DbDataSource
    {
        public override string ConnectionString => text;

        protected override DbConnection CreateDbConnection() => throw new NotSupportedException("Identity only.");
    }

    private static DatabaseGate GateOf(string connectionString)
    {
        var source = new TextSource(connectionString);
        return new GatedDataSource(PostgresProvider.Instance, source, source, source).Gate;
    }

    [Fact(DisplayName = "the registry compares a database name case-sensitively: d and D are two gates")]
    public void Database_name_case_separates_gates()
    {
        var host = "Host=case-" + Guid.NewGuid().ToString("N") + ".invalid";

        Assert.NotSame(GateOf(host + ";Database=d"), GateOf(host + ";Database=D"));
    }
}
